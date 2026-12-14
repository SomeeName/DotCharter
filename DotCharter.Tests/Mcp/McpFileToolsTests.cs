using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Over a real MCP client (#1295): the File menu's Rocksmith XML import and the package fields are <c>propose_steps</c>
///     steps that are held, write nothing while they wait and apply as one undo step; the Guitar Pro, Editor on Fire and sheet
///     PDF exports write into the project's own <c>export/</c> folder only, and every path outside the rules is refused.
///     Each test works in a temp project folder it creates and deletes.
/// </summary>
[Collection("AlphaTab")]
public sealed class McpFileToolsTests : IDisposable
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dc-mcp-file-" + Guid.NewGuid().ToString("N"));

    public McpFileToolsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public async Task Rs_xml_import_is_held_then_merges_as_one_undo_step()
    {
        var f = new ChartProposalFixture();
        await using var rig = await McpTestRig.StartAsync(f);
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");
        File.WriteAllText(Path.Combine(_dir, "lyrics.xml"),
            "<vocals count=\"3\"><vocal time=\"1.000\" note=\"60\" length=\"0.400\" lyric=\"Hey\" />" +
            "<vocal time=\"1.500\" note=\"60\" length=\"0.400\" lyric=\"you\" /><vocal time=\"2.000\" note=\"60\" length=\"0.400\" lyric=\"there+\" /></vocals>");
        var vocalTracks = f.Project.VocalTracks.Count;
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();

        var held = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "importRsXml", path = "lyrics.xml" }));
        var (missing, missingError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "importRsXml", path = "nope.xml" }));
        var (network, networkError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "importRsXml", path = @"\\server\share\a.xml" }));
        File.WriteAllText(Path.Combine(_dir, "bad.xml"), "<other />");
        var bad = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "importRsXml", path = "bad.xml" }));

        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.True(missingError, missing);
        Assert.Contains("not an existing file", missing, StringComparison.Ordinal);
        Assert.True(networkError, network);
        Assert.Equal(ChartProposalRejectionCodes.Malformed, bad.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.Equal(vocalTracks, f.Project.VocalTracks.Count);

        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(held.GetProperty("id").GetString()!, f.Project, f.History));
        Assert.Single(f.History.GetUndoSteps());
        Assert.Equal(vocalTracks + 1, f.Project.VocalTracks.Count);
        f.History.Undo();
        Assert.Equal(vocalTracks, f.Project.VocalTracks.Count);
    }

    [Fact]
    public async Task Package_fields_are_held_refused_outside_the_folder_and_undo_restores()
    {
        var f = new ChartProposalFixture();
        f.Project.Chart.DlcKey = "OldKey123";
        await using var rig = await McpTestRig.StartAsync(f);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var (noFile, noFileError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "setPackageMetadata", cover = "cover.png" }));
        Assert.True(noFileError, noFile);
        Assert.Contains("no file yet", noFile, StringComparison.Ordinal);

        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");
        File.WriteAllBytes(Path.Combine(_dir, "cover.png"), [0x89, 0x50, 0x4E, 0x47]);
        var outside = Path.Combine(Path.GetTempPath(), "dc-mcp-outside-" + Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(outside, [1]);
        try
        {
            var (escape, escapeError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "setPackageMetadata", cover = outside }));
            Assert.True(escapeError, escape);
            Assert.Contains("inside the project folder", escape, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(outside);
        }

        var badKey = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "setPackageMetadata", dlcKey = "ab" }));
        Assert.Equal(ChartProposalRejectionCodes.Malformed, badKey.GetProperty("rejections")[0].GetProperty("code").GetString());

        var held = await rig.ReadAsync("propose_steps", Steps(revision,
            new { op = "setPackageMetadata", dlcKey = "NewKey456", artistSort = "Band, The", titleSort = "Song", cover = "cover.png" }));
        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal("OldKey123", f.Project.Chart.DlcKey);

        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(held.GetProperty("id").GetString()!, f.Project, f.History));
        Assert.Single(f.History.GetUndoSteps());
        Assert.Equal("NewKey456", f.Project.Chart.DlcKey);
        Assert.Equal("Band, The", f.Project.Chart.ArtistSort);
        Assert.Equal("cover.png", f.Project.Chart.CoverArtPath);
        f.History.Undo();
        Assert.Equal("OldKey123", f.Project.Chart.DlcKey);
        Assert.Equal("", f.Project.Chart.CoverArtPath);
    }

    [Fact]
    public async Task Exports_write_only_into_the_project_export_folder()
    {
        var f = new ChartProposalFixture();
        f.Project.Chart.SongName = "Tune";
        await using var rig = await McpTestRig.StartAsync(f);
        var (noFile, noFileError) = await rig.CallAsync("export_eof");
        Assert.True(noFileError, noFile);
        Assert.Contains("no file yet", noFile, StringComparison.Ordinal);

        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");
        var before = f.Snapshot();
        var export = Path.Combine(_dir, "export");
        foreach (var (tool, args, file) in new (string, object?, string)[]
                 {
                     ("export_eof", null, "Tune.eof"), ("export_guitar_pro", Lead, "Tune - Lead.gp"), ("export_sheet_pdf", Lead, "Tune - Lead.pdf")
                 })
        {
            var done = await rig.ReadAsync(tool, args);
            Assert.Equal("exported", done.GetProperty("status").GetString());
            Assert.Equal(Path.Combine(export, file), done.GetProperty("path").GetString());
            Assert.True(new FileInfo(Path.Combine(export, file)).Length > 0, tool);
        }

        Assert.Equal(["export"], Directory.GetFileSystemEntries(_dir).Select(Path.GetFileName));
        Assert.Equal(before, f.Snapshot());
        Assert.Empty(f.History.GetUndoSteps());

        rig.Chart.Project = null;
        var (closed, closedError) = await rig.CallAsync("export_guitar_pro", Lead);
        Assert.True(closedError, closed);
        Assert.Contains("no chart is open", closed, StringComparison.Ordinal);
    }

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };
}
