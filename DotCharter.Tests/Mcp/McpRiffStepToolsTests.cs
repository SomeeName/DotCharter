using DotCharter.Services.Editing.Catalog;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Tests.Services.Editing.Proposals;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1289 over a real MCP client: <c>get_riffs</c> lists the riff library, and <c>captureRiff</c>, <c>pasteRiff</c>,
///     <c>renameRiff</c> and <c>deleteRiff</c> are listed by <c>list_operations</c> with their fields and refusals and
///     read from <c>propose_steps</c>, held or refused, writing nothing (chart or library) while they wait. The library
///     lives in the test's own temp folder.
/// </summary>
public sealed class McpRiffStepToolsTests : IDisposable
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dotcharter-mcp-riffs", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [Fact]
    public async Task Riff_library_is_read_and_its_steps_are_listed_and_held_or_refused()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        var library = new PhraseCatalogService(FixedChordNamingPolicy.Default, _folder, new RscpChartSerializer(), new FakeAppLogger());
        var run = library.Add("Run", fixture.Arrangement,
            fixture.Level.Notes.Where(n => n.Position >= ChartProposalFixture.At(20) && n.Position < ChartProposalFixture.At(24)), [], [], [])!;
        await using var rig = await McpTestRig.StartAsync(fixture, riffs: library);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var before = fixture.Snapshot();
        var files = Directory.GetFiles(_folder).Order().ToList();
        var touched = 0;
        library.CatalogChanged += () => touched++;

        var riff = Assert.Single((await rig.ReadAsync("get_riffs")).GetProperty("riffs").EnumerateArray());
        Assert.Equal(run.Id, riff.GetProperty("riff").GetString());
        Assert.Equal("Run", riff.GetProperty("name").GetString());
        Assert.Equal(4, riff.GetProperty("notes").GetInt32());

        var rows = (await rig.ReadListAsync("list_operations", "operations")).ToList();
        string[] Fields(string op) => [.. rows.Single(r => r.GetProperty("op").GetString() == op).GetProperty("fields").EnumerateArray().Select(f => f.GetString()!)];
        string[] Refusals(string op) => [.. rows.Single(r => r.GetProperty("op").GetString() == op).GetProperty("refusals").EnumerateArray().Select(f => f.GetString()!)];
        string Description(string op) => rows.Single(r => r.GetProperty("op").GetString() == op).GetProperty("description").GetString()!;
        Assert.Equal(["arrangement", "level", "fromMeasure", "toMeasure", "name"], Fields("captureRiff"));
        Assert.Contains(ChartProposalRejectionCodes.PlayOnly, Refusals("captureRiff"));
        Assert.Equal(["arrangement", "level", "at", "riff", "name"], Fields("pasteRiff"));
        Assert.Contains(ChartProposalRejectionCodes.RiffAmbiguous, Refusals("pasteRiff"));
        Assert.Contains(ChartProposalRejectionCodes.RiffDoesNotFit, Refusals("pasteRiff"));
        Assert.Equal(["riff", "name"], Fields("renameRiff"));
        Assert.Equal(["riff"], Fields("deleteRiff"));
        Assert.Contains(ChartProposalRejectionCodes.UnknownRiff, Refusals("deleteRiff"));
        // The library steps say plainly that they change the library on disk, not the chart.
        Assert.All(["captureRiff", "renameRiff", "deleteRiff"], op => Assert.Contains("not the chart", Description(op), StringComparison.Ordinal));

        // Beat 0 is measure 1 beat 1; beat 28 is measure 8 beat 1.
        var capture = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "captureRiff", arrangement = Lead, fromMeasure = 1, toMeasure = 2, name = "Intro" }));
        var paste = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "pasteRiff", arrangement = Lead, at = "8.1", riff = run.Id }));
        var pasteByName = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "pasteRiff", arrangement = Lead, at = "8.1", name = "run" }));
        var rename = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "renameRiff", riff = run.Id, name = "Bridge run" }));
        var delete = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "deleteRiff", riff = run.Id }));
        var unknown = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "deleteRiff", riff = "nope" }));
        var (extra, extraError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "deleteRiff", riff = run.Id, at = "1.1" }));

        Assert.All([capture, paste, pasteByName, rename, delete], v => Assert.True(v.GetProperty("status").GetString() == "held", v.ToString()));
        Assert.Equal(ChartProposalRejectionCodes.UnknownRiff, unknown.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(extraError, extra);
        Assert.Equal(before, fixture.Snapshot());
        Assert.Equal(files, Directory.GetFiles(_folder).Order().ToList());
        Assert.Equal("Run", Assert.Single(library.Entries).Name);
        Assert.Equal(0, touched);
    }

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };
}
