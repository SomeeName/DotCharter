using System.IO.Compression;
using System.Text;
using DotCharter.Services.Import.GuitarPro;
using DotCharter.Services.Parsing.GuitarPro;

namespace DotCharter.Tests.Services.Parsing.GuitarPro;

/// <summary>
///     The ported Editor-on-Fire beat-text and marker import settings, exercised
///     through the real gpif importer:
///     <list type="bullet">
///         <item>beat text "T"/"S"/"P" → tap / slap / pop on the note;</item>
///         <item>section markers (and free-text markers) → RS phrases, plus
///         section EventPoints when the name is a valid RS section.</item>
///     </list>
/// </summary>
public sealed class GpBeatTextAndMarkerImportTests
{
    [Theory]
    [InlineData("3.00", true)]
    [InlineData("4.06", true)]
    [InlineData("5.00", true)]
    [InlineData("5.10", true)]
    [InlineData("5.10", false)]
    public void LegacyMarkers_RespectSettingAndRepeatPlayback(string version, bool enabled)
    {
        var bar = new FxMeasure { Marker = " chorus ", RepeatStart = true, RepeatTotalPasses = 2 }
            .AddVoice(FxBeat.Note(0, 0, 5));
        var path = LegacyGpFixtureBuilder.WriteFile(version, [bar]);
        try
        {
            var importer = new GpImporter(TestChordNaming.Policy);
            var result = importer.ImportTracksWithMetadata(path, [1],
                GpImportSettings.Default with { MarkersToSections = enabled });
            var arrangement = Assert.Single(result.Arrangements);
            if (!enabled)
            {
                Assert.Empty(arrangement.EventPoints);
                return;
            }

            Assert.Equal([new FractionalPosition(0), new FractionalPosition(4)],
                arrangement.EventPoints.Select(e => e.Position));
            Assert.All(arrangement.EventPoints, e =>
            {
                Assert.Equal("chorus", e.Phrase);
                Assert.Equal("chorus", e.Section);
            });
            Assert.Contains("chorus", arrangement.Phrases);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string WriteGpFile(string gpif)
    {
        var path = Path.Combine(Path.GetTempPath(), $"dotcharter-gpmarker-{Guid.NewGuid():N}.gp");
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        var entry = zip.CreateEntry("Content/score.gpif");
        using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
        writer.Write(gpif);
        return path;
    }

    private static Arrangement Import(string gpif, GpImportSettings settings)
    {
        var path = WriteGpFile(gpif);
        try
        {
            var importer = new GpImporter(TestChordNaming.Policy);
            var tracks = importer.GetAvailableTracks(path);
            return Assert.Single(importer.ImportTracks(path, tracks.Select(t => t.Id).ToList(), settings));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static string Note(int id, int str, int fret) => $"""
        <Note id="{id}"><Properties>
          <Property name="String"><String>{str}</String></Property>
          <Property name="Fret"><Fret>{fret}</Fret></Property>
        </Properties></Note>
        """;

    // One 4/4 bar, one whole-note beat carrying the given free text + a single note.
    private static string SingleBeatText(string freeText) => $"""
        <GPIF>
          <Score><Title>Beat Text Fixture</Title></Score>
          <MasterTrack><Tracks>0</Tracks></MasterTrack>
          <Tracks>
            <Track id="0"><Name>Lead</Name>
              <Staves><Staff><Properties>
                <Property name="Tuning"><Pitches>40 45 50 55 59 64</Pitches></Property>
              </Properties></Staff></Staves>
            </Track>
          </Tracks>
          <MasterBars><MasterBar><Time>4/4</Time><Bars>0</Bars></MasterBar></MasterBars>
          <Bars><Bar id="0"><Voices>0 -1 -1 -1</Voices></Bar></Bars>
          <Voices><Voice id="0"><Beats>0</Beats></Voice></Voices>
          <Beats><Beat id="0"><Rhythm ref="0" /><FreeText>{freeText}</FreeText><Notes>0</Notes></Beat></Beats>
          <Notes>{Note(0, 2, 5)}</Notes>
          <Rhythms><Rhythm id="0"><NoteValue>Whole</NoteValue></Rhythm></Rhythms>
        </GPIF>
        """;

    // Two 4/4 bars each with a section marker + a single note.
    private static string TwoSectionMarkers(string bar0Section, string bar1Section) => $"""
        <GPIF>
          <Score><Title>Marker Fixture</Title></Score>
          <MasterTrack><Tracks>0</Tracks></MasterTrack>
          <Tracks>
            <Track id="0"><Name>Lead</Name>
              <Staves><Staff><Properties>
                <Property name="Tuning"><Pitches>40 45 50 55 59 64</Pitches></Property>
              </Properties></Staff></Staves>
            </Track>
          </Tracks>
          <MasterBars>
            <MasterBar><Time>4/4</Time><Section><Text>{bar0Section}</Text></Section><Bars>0</Bars></MasterBar>
            <MasterBar><Time>4/4</Time><Section><Text>{bar1Section}</Text></Section><Bars>1</Bars></MasterBar>
          </MasterBars>
          <Bars>
            <Bar id="0"><Voices>0 -1 -1 -1</Voices></Bar>
            <Bar id="1"><Voices>1 -1 -1 -1</Voices></Bar>
          </Bars>
          <Voices>
            <Voice id="0"><Beats>0</Beats></Voice>
            <Voice id="1"><Beats>1</Beats></Voice>
          </Voices>
          <Beats>
            <Beat id="0"><Rhythm ref="0" /><Notes>0</Notes></Beat>
            <Beat id="1"><Rhythm ref="0" /><Notes>1</Notes></Beat>
          </Beats>
          <Notes>{Note(0, 2, 5)}{Note(1, 2, 5)}</Notes>
          <Rhythms><Rhythm id="0"><NoteValue>Whole</NoteValue></Rhythm></Rhythms>
        </GPIF>
        """;

    [Theory]
    [InlineData("T", HopoType.Tap)]
    [InlineData("t", HopoType.Tap)]
    [InlineData(" T ", HopoType.Tap)]
    public void BeatText_TapMarker_SetsTapHopo(string text, HopoType expected)
    {
        var arr = Import(SingleBeatText(text), GpImportSettings.Default);
        Assert.Equal(expected, Assert.Single(arr.Levels[0].Notes).Hopo);
    }

    [Theory]
    [InlineData("S", BassPickingType.Slap)]
    [InlineData("P", BassPickingType.Pop)]
    public void BeatText_SlapPopMarkers_SetBassPicking(string text, BassPickingType expected)
    {
        var arr = Import(SingleBeatText(text), GpImportSettings.Default);
        Assert.Equal(expected, Assert.Single(arr.Levels[0].Notes).BassPicking);
    }

    [Fact]
    public void BeatText_IsIgnored_WhenSettingOff()
    {
        var arr = Import(SingleBeatText("T"), new GpImportSettings { BeatTextTechniques = false });
        Assert.Equal(HopoType.None, Assert.Single(arr.Levels[0].Notes).Hopo);
    }

    [Fact]
    public void SectionMarkers_ImportAsPhrasesAndSections_WhenOn()
    {
        // "Verse" is a valid RS section; "Zibble" is not → phrase-only.
        var arr = Import(TwoSectionMarkers("Verse", "Zibble"),
            new GpImportSettings { MarkersToSections = true });

        Assert.Equal(2, arr.EventPoints.Count);
        var verse = arr.EventPoints.First(e => e.Phrase == "Verse");
        Assert.Equal("verse", verse.Section);
        var zibble = arr.EventPoints.First(e => e.Phrase == "Zibble");
        Assert.Equal("", zibble.Section);

        Assert.Contains("Verse", arr.Phrases);
        Assert.Contains("Zibble", arr.Phrases);
    }

    /// <summary>
    ///     The whole File ▸ Import ▸ Guitar Pro (add new) path, the one the MCP importGuitarPro step runs too: with the
    ///     markers setting on, a tab's section markers end up as sections of the new arrangement at the bars that carry
    ///     them, whether the score's tempo map replaces the beat map or the tab goes onto the map already there (#1368).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SectionMarkers_ReachTheProject_ThroughTheAddNewImport(bool replaceGrid)
    {
        var path = WriteGpFile(TwoSectionMarkers("Intro", "Verse 2"));
        try
        {
            var config = new AppConfig { GpImportMarkersToSections = true };
            var importer = new GpImporter(TestChordNaming.Policy);
            var ids = importer.GetAvailableTracks(path).Select(t => t.Id).ToList();
            var result = importer.ImportTracksWithMetadata(path, ids, GpImportSettings.FromConfig(config));
            var project = new ChartProject();
            for (var beat = 0; beat <= 8; beat++)
                project.Beats.Add(new BeatMarker { Time = beat * 500.0, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4 });

            GpAddNewImport.Apply(project, result, config, replaceGrid);

            var sections = project.Arrangements[^1].EventPoints.Where(e => !string.IsNullOrEmpty(e.Section)).OrderBy(e => e.Position).ToList();
            Assert.Equal(["intro", "verse"], sections.Select(e => e.Section));
            Assert.Equal([new FractionalPosition(0), new FractionalPosition(4)], sections.Select(e => e.Position));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void SectionMarkers_AreNotImported_WhenOff()
    {
        var arr = Import(TwoSectionMarkers("Verse", "Chorus"), GpImportSettings.Default);
        Assert.Empty(arr.EventPoints);
    }

    [Fact]
    public void FreeTextMarker_ImportsAsPhrase_WhenNotATechniqueLetter()
    {
        // A non-technique free text is a section/phrase marker, not a technique.
        var arr = Import(SingleBeatText("Solo"), new GpImportSettings { MarkersToSections = true });
        var ev = Assert.Single(arr.EventPoints);
        Assert.Equal("Solo", ev.Phrase);
        Assert.Equal("solo", ev.Section);
        Assert.Equal(HopoType.None, Assert.Single(arr.Levels[0].Notes).Hopo);
    }
}
