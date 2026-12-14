using System.IO.Compression;
using System.Text;
using DotCharter.Services.Import.GuitarPro;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     <c>diff_tab</c> over a real MCP client (#1571): a small tab imported into a chart, the arrangement then edited (a note
///     removed, a fret changed, a vibrato dropped, a note moved), and the tool lists exactly those edits. An untouched
///     arrangement gives no rows.
/// </summary>
public sealed class McpTabDiffToolTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dc-tabdiff-" + Guid.NewGuid().ToString("N"));

    public McpTabDiffToolTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public async Task The_edits_made_after_the_import_are_listed_and_nothing_else()
    {
        var (fixture, imported, file) = Imported();
        var notes = imported.Levels[0].Notes;
        notes.Remove(notes.Single(n => n.StringIndex == 1 && n.Fret == 7));
        notes.Single(n => n.StringIndex == 1 && n.Fret == 9).Fret = 10;
        notes.Single(n => n.StringIndex == 2 && n.Fret == 5).Vibrato = false;
        notes.Single(n => n.StringIndex == 0 && n.Fret == 3).Position = ChartProposalFixture.At(7);
        await using var rig = await McpTestRig.StartAsync(fixture);
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");

        var result = await rig.ReadAsync("diff_tab", new { arrangement = new { arrangement = 1, arrangementName = "Lead" } });

        var rows = result.GetProperty("differences").EnumerateArray().ToList();
        Assert.Equal(["techniques", "missing", "otherPitch", "otherRhythm"], rows.Select(r => r.GetProperty("category").GetString()));
        Assert.Equal(["Vibrato"], rows[0].GetProperty("fields").EnumerateArray().Select(f => f.GetString()));
        Assert.Equal((7, "1.3"), (rows[1].GetProperty("fromFret").GetInt32(), rows[1].GetProperty("at").GetProperty("at").GetString()));
        Assert.Equal((9, 10), (rows[2].GetProperty("fromFret").GetInt32(), rows[2].GetProperty("toFret").GetInt32()));
        Assert.Equal((0, 3), (rows[3].GetProperty("string").GetInt32(), rows[3].GetProperty("fret").GetInt32()));
        Assert.Equal(file, fixture.Project.GpSourceFile);
    }

    [Fact]
    public async Task A_track_the_chart_still_matches_gives_no_rows()
    {
        var (fixture, _, _) = Imported();
        await using var rig = await McpTestRig.StartAsync(fixture);
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");

        var result = await rig.ReadAsync("diff_tab", new { arrangement = new { arrangement = 1, arrangementName = "Lead" } });

        Assert.Empty(result.GetProperty("differences").EnumerateArray());
    }

    [Fact]
    public async Task A_project_with_no_recorded_tab_says_so()
    {
        await using var rig = await McpTestRig.StartAsync(new ChartProposalFixture());
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");

        var result = await rig.ReadAsync("diff_tab", new { arrangement = new { arrangement = 0, arrangementName = "Lead" } });

        Assert.Contains("does not record", result.GetProperty("unavailable").GetString());
    }

    private (ChartProposalFixture Fixture, Arrangement Imported, string File) Imported()
    {
        var file = WriteTab();
        var fixture = new ChartProposalFixture();
        var importer = new GpImporter(TestChordNaming.Policy);
        var result = importer.ImportTracksWithMetadata(file, [.. importer.GetAvailableTracks(file).Select(t => t.Id)]);
        var outcome = GpAddNewImport.Apply(fixture.Project, result, new AppConfig(), replaceTempoMap: false, sourceFile: file);
        return (fixture, outcome.Imported[0], file);
    }

    /// <summary>Two bars of 4/4: half notes s2f5 (vibrato) and s1f7, then s1f9 and s0f3.</summary>
    private string WriteTab()
    {
        const string gpif = """
            <GPIF>
              <Score><Title>Diff Fixture</Title></Score>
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
                <MasterBar><Time>4/4</Time><Bars>1</Bars></MasterBar>
              </MasterBars>
              <Bars>
                <Bar id="0"><Voices>0 -1 -1 -1</Voices></Bar>
                <Bar id="1"><Voices>1 -1 -1 -1</Voices></Bar>
              </Bars>
              <Voices>
                <Voice id="0"><Beats>0 1</Beats></Voice>
                <Voice id="1"><Beats>2 3</Beats></Voice>
              </Voices>
              <Beats>
                <Beat id="0"><Rhythm ref="0" /><Notes>0</Notes></Beat>
                <Beat id="1"><Rhythm ref="0" /><Notes>1</Notes></Beat>
                <Beat id="2"><Rhythm ref="0" /><Notes>2</Notes></Beat>
                <Beat id="3"><Rhythm ref="0" /><Notes>3</Notes></Beat>
              </Beats>
              <Notes>
                <Note id="0"><Vibrato>Slight</Vibrato><Properties><Property name="String"><String>2</String></Property><Property name="Fret"><Fret>5</Fret></Property></Properties></Note>
                <Note id="1"><Properties><Property name="String"><String>1</String></Property><Property name="Fret"><Fret>7</Fret></Property></Properties></Note>
                <Note id="2"><Properties><Property name="String"><String>1</String></Property><Property name="Fret"><Fret>9</Fret></Property></Properties></Note>
                <Note id="3"><Properties><Property name="String"><String>0</String></Property><Property name="Fret"><Fret>3</Fret></Property></Properties></Note>
              </Notes>
              <Rhythms>
                <Rhythm id="0"><NoteValue>Half</NoteValue></Rhythm>
              </Rhythms>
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
