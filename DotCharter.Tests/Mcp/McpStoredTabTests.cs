using System.IO.Compression;
using System.Text;
using DotCharter.Services.Import.GuitarPro;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>Stored tabs (#1642): <c>get_tab</c> and <c>diff_tab</c> read the project's own copy, so they work after the original file is gone.</summary>
public sealed class McpStoredTabTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dc-stored-mcp-" + Guid.NewGuid().ToString("N"));

    public McpStoredTabTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private (ChartProposalFixture Fixture, string Original) ImportedWithCopy()
    {
        var original = WriteTab();
        var fixture = new ChartProposalFixture();
        var importer = new GpImporter(TestChordNaming.Policy);
        var result = importer.ImportTracksWithMetadata(original, [.. importer.GetAvailableTracks(original).Select(t => t.Id)]);
        var projectPath = Path.Combine(_dir, "song.dcproj");
        var outcome = GpAddNewImport.Apply(fixture.Project, result, new AppConfig(), replaceTempoMap: false, sourceFile: original);
        var stored = ProjectTabStore.Store(fixture.Project, projectPath, original, DateTime.UtcNow)!;
        ProjectTabStore.Link(fixture.Project, outcome.Imported[0], stored, result.ArrangementsByTrackId.Keys.Single(), "Lead");
        return (fixture, original);
    }

    [Fact]
    public async Task DiffTab_AndGetTab_ReadTheStoredCopy_AfterTheOriginalIsDeleted()
    {
        var (fixture, original) = ImportedWithCopy();
        File.Delete(original);
        await using var rig = await McpTestRig.StartAsync(fixture);
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");

        var diff = await rig.ReadAsync("diff_tab", new { arrangement = new { arrangement = 1, arrangementName = "Lead" } });
        var tab = await rig.ReadAsync("get_tab");

        Assert.False(diff.TryGetProperty("unavailable", out var why), why.ToString());
        Assert.Empty(diff.GetProperty("differences").EnumerateArray());
        Assert.False(tab.TryGetProperty("unavailable", out var tabWhy), tabWhy.ToString());
        Assert.Equal(["Lead"], tab.GetProperty("tracks").EnumerateArray().Select(t => t.GetString()));
    }

    [Fact]
    public async Task WithNoStoredCopy_ADeletedOriginalIsStillReportedAsGone()
    {
        var (fixture, original) = ImportedWithCopy();
        fixture.Project.StoredTabs.Clear();
        fixture.Project.TabLinks.Clear();
        fixture.Project.GpSourceFile = original;
        File.Delete(original);
        await using var rig = await McpTestRig.StartAsync(fixture);
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");

        var tab = await rig.ReadAsync("get_tab");

        Assert.Contains("not on disk", tab.GetProperty("unavailable").GetString());
    }

    private string WriteTab()
    {
        const string gpif = """
            <GPIF>
              <Score><Title>Stored Fixture</Title></Score>
              <MasterTrack><Tracks>0</Tracks></MasterTrack>
              <Tracks>
                <Track id="0"><Name>Lead</Name>
                  <Staves><Staff><Properties>
                    <Property name="Tuning"><Pitches>40 45 50 55 59 64</Pitches></Property>
                  </Properties></Staff></Staves>
                </Track>
              </Tracks>
              <MasterBars>
                <MasterBar><Time>4/4</Time><Bars>0</Bars></MasterBar>
              </MasterBars>
              <Bars><Bar id="0"><Voices>0 -1 -1 -1</Voices></Bar></Bars>
              <Voices><Voice id="0"><Beats>0 1</Beats></Voice></Voices>
              <Beats>
                <Beat id="0"><Rhythm ref="0" /><Notes>0</Notes></Beat>
                <Beat id="1"><Rhythm ref="0" /><Notes>1</Notes></Beat>
              </Beats>
              <Notes>
                <Note id="0"><Properties><Property name="String"><String>2</String></Property><Property name="Fret"><Fret>5</Fret></Property></Properties></Note>
                <Note id="1"><Properties><Property name="String"><String>1</String></Property><Property name="Fret"><Fret>7</Fret></Property></Properties></Note>
              </Notes>
              <Rhythms><Rhythm id="0"><NoteValue>Half</NoteValue></Rhythm></Rhythms>
            </GPIF>
            """;
        var path = Path.Combine(_dir, "tab.gp");
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        using var writer = new StreamWriter(zip.CreateEntry("Content/score.gpif").Open(), Encoding.UTF8);
        writer.Write(gpif);
        return path;
    }
}
