using System.IO.Compression;
using System.Text;
using DotCharter.Services.Infrastructure.Backup;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Services.Parsing.GuitarPro;

/// <summary>
///     #1478: Settings ▸ Files ▸ Tab import has one switch per note mark. On (the default) a mark imports as itself; off,
///     as the import wrote it before the mark existed. A slide-in has three choices: the mark, a start note and slide
///     whose fret follows the hand position (#1475), or nothing. A slide-out stays an unpitched slide either way.
/// </summary>
public sealed class GpImportMarkSwitchTests
{
    // Two bars of quarters on one synthetic score: staccato 5, accent 7, left-hand tap 9, plain 5, a slide-in to 12,
    // a dead pick scrape on the low string, a slide-out down from 7, plain 5.
    private static readonly string Tab = Score(
        Note(0, 3, 5, accent: 1) + Note(1, 3, 7, accent: 4) + Note(2, 3, 9, props: Prop("LeftHandTapped", "<Enable />"))
        + Note(3, 3, 5) + Note(4, 3, 12, props: Slide(16))
        + Note(5, 0, 0, props: Prop("Muted", "<Enable />") + Slide(GpPickScrape.UpFlag))
        + Note(6, 2, 7, props: Slide(4)) + Note(7, 3, 5));

    [Fact]
    public void EveryMarkImportsAsItself_ByDefault()
    {
        var level = Import(GpImportSettings.Default);

        Assert.True(NoteAt(level, 3, 5, first: true).Staccato);
        Assert.True(NoteAt(level, 3, 7).Accent);
        Assert.True(NoteAt(level, 3, 9).LeftHandTap);
        Assert.Equal(SlideInDirection.FromBelow, NoteAt(level, 3, 12).SlideIn);
        Assert.Contains(level.Notes, n => n.PickScrape);
        AssertSlideOutIsUnpitched(level);
    }

    [Fact]
    public void StaccatoOff_ImportsAPlainNote()
    {
        var note = NoteAt(Import(GpImportSettings.Default with { StaccatoMark = false }), 3, 5, first: true);

        Assert.False(note.Staccato);
        Assert.False(note.Accent);
    }

    [Fact]
    public void AccentOff_ImportsNoAccent()
    {
        var level = Import(GpImportSettings.Default with { AccentMark = false });

        Assert.DoesNotContain(level.Notes, n => n.Accent);
        Assert.True(NoteAt(level, 3, 5, first: true).Staccato);
    }

    [Fact]
    public void LeftHandTapOff_ImportsAHammerOn()
    {
        var note = NoteAt(Import(GpImportSettings.Default with { LeftHandTapMark = false }), 3, 9);

        Assert.False(note.LeftHandTap);
        Assert.Equal(HopoType.HammerOn, note.Hopo);
    }

    [Fact]
    public void PickScrapeOff_ImportsTheRocksmithSpelling()
    {
        var level = Import(GpImportSettings.Default with { PickScrapeMark = false });

        Assert.DoesNotContain(level.Notes, n => n.PickScrape);
        var scrape = Assert.Single(level.Notes, n => n.StringIndex == 0);
        Assert.Equal((HopoType.Tap, true, true, true, MuteType.None),
            (scrape.Hopo, scrape.Tremolo, scrape.UnpitchedSlide, scrape.Ignore, scrape.Mute));
        Assert.NotNull(scrape.SlideTo);
    }

    [Fact]
    public void SlideInIgnore_ImportsAPlainNote()
    {
        var level = Import(GpImportSettings.Default with { SlideIns = GpSlideInImport.Ignore });

        var note = NoteAt(level, 3, 12);
        Assert.Equal(SlideInDirection.None, note.SlideIn);
        Assert.DoesNotContain(level.Notes, n => n.SlideTo == 12);
        AssertSlideOutIsUnpitched(level);
    }

    [Fact]
    public void SlideInStartNote_ImportsAStartNoteOnTheHandRuleFret_AsTheExportBuildsIt()
    {
        var marked = Import(GpImportSettings.Default);
        var level = Import(GpImportSettings.Default with { SlideIns = GpSlideInImport.StartNote });

        var start = Assert.Single(level.Notes, n => n.SlideTo == 12 && !n.UnpitchedSlide);
        Assert.True(start.LinkNext);
        Assert.True(start.Fret is > 0 and < 12);
        var target = NoteAt(marked, 3, 12);
        var anchors = marked.Anchors.ToList();
        var lead = RocksmithSlideIns.LeadLength(target.NotationDuration is { } d ? new FractionalPosition(0, d) : target.Sustain);
        Assert.Equal(RocksmithSlideIns.StartFret(target, target.Position, target.Position + lead, anchors, 2, 0), start.Fret);
        Assert.DoesNotContain(level.Notes, n => n.SlideIn != SlideInDirection.None);
        Assert.Equal(start.Position + lead, NoteAt(level, 3, 12).Position);
        AssertSlideOutIsUnpitched(level);
    }

    [Fact]
    public void TheSwitchesReadTheConfig_AndTheMcpImportKeepsEveryMark()
    {
        var config = new AppConfig
        {
            GpImportStaccatoMark = false, GpImportAccentMark = false, GpImportLeftHandTapMark = false,
            GpImportPickScrapeMark = false, GpImportSlideIns = 2
        };

        var settings = GpImportSettings.FromConfig(config);
        Assert.Equal((false, false, false, false, GpSlideInImport.Ignore),
            (settings.StaccatoMark, settings.AccentMark, settings.LeftHandTapMark, settings.PickScrapeMark, settings.SlideIns));
        var mcp = settings.WithEveryMark();
        Assert.Equal((true, true, true, true, GpSlideInImport.Mark),
            (mcp.StaccatoMark, mcp.AccentMark, mcp.LeftHandTapMark, mcp.PickScrapeMark, mcp.SlideIns));
        Assert.Equal(GpSlideInImport.Mark, GpImportSettings.FromConfig(new AppConfig { GpImportSlideIns = 9 }).SlideIns);
    }

    [Theory]
    [InlineData(nameof(AppConfig.GpImportStaccatoMark))]
    [InlineData(nameof(AppConfig.GpImportAccentMark))]
    [InlineData(nameof(AppConfig.GpImportLeftHandTapMark))]
    [InlineData(nameof(AppConfig.GpImportPickScrapeMark))]
    [InlineData(nameof(AppConfig.GpImportSlideIns))]
    public void EverySwitch_IsABackedUpPreference(string setting) =>
        Assert.Equal(BackupSettingKind.Value, AppConfigBackupFilter.KindOf(setting));

    private static void AssertSlideOutIsUnpitched(ChartLevel level)
    {
        var slideOut = NoteAt(level, 2, 7);
        Assert.True(slideOut.UnpitchedSlide);
        Assert.Equal(SlideInDirection.None, slideOut.SlideIn);
    }

    private static GuitarNote NoteAt(ChartLevel level, int stringIndex, int fret, bool first = false)
    {
        var notes = level.Notes.Where(n => n.StringIndex == stringIndex && n.Fret == fret).OrderBy(n => n.Position).ToList();
        return first ? notes[0] : Assert.Single(notes);
    }

    private static string Prop(string name, string body) => $"<Property name=\"{name}\">{body}</Property>";

    private static string Slide(int flags) => Prop("Slide", $"<Flags>{flags}</Flags>");

    private static string Note(int id, int stringIndex, int fret, int accent = 0, string props = "") => $"""
        <Note id="{id}">{(accent > 0 ? $"<Accent>{accent}</Accent>" : "")}<Properties>
          <Property name="String"><String>{stringIndex}</String></Property>
          <Property name="Fret"><Fret>{fret}</Fret></Property>
          {props}
        </Properties></Note>
        """;

    /// <summary>Two 4/4 bars of quarters, one note each.</summary>
    private static string Score(string notes) => $"""
        <GPIF>
          <Score><Title>Mark switch fixture</Title></Score>
          <MasterTrack><Tracks>0</Tracks></MasterTrack>
          <Tracks><Track id="0"><Name>Lead</Name><Staves><Staff><Properties>
            <Property name="Tuning"><Pitches>40 45 50 55 59 64</Pitches></Property>
          </Properties></Staff></Staves></Track></Tracks>
          <MasterBars>
            <MasterBar><Time>4/4</Time><Bars>0</Bars></MasterBar>
            <MasterBar><Time>4/4</Time><Bars>1</Bars></MasterBar>
          </MasterBars>
          <Bars>
            <Bar id="0"><Voices>0 -1 -1 -1</Voices></Bar>
            <Bar id="1"><Voices>1 -1 -1 -1</Voices></Bar>
          </Bars>
          <Voices><Voice id="0"><Beats>0 1 2 3</Beats></Voice><Voice id="1"><Beats>4 5 6 7</Beats></Voice></Voices>
          <Beats>{string.Concat(Enumerable.Range(0, 8).Select(i => $"<Beat id=\"{i}\"><Rhythm ref=\"0\" /><Notes>{i}</Notes></Beat>"))}</Beats>
          <Rhythms><Rhythm id="0"><NoteValue>Quarter</NoteValue></Rhythm></Rhythms>
          <Notes>{notes}</Notes>
        </GPIF>
        """;

    private static ChartLevel Import(GpImportSettings settings)
    {
        var path = Path.Combine(Path.GetTempPath(), $"dotcharter-gpmarks-{Guid.NewGuid():N}.gp");
        using (var fs = File.Create(path))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry("Content/score.gpif").Open(), Encoding.UTF8))
        {
            writer.Write(Tab);
        }

        try
        {
            var arrangement = Assert.Single(new GpImporter(TestChordNaming.Policy).ImportTracksWithMetadata(path, [0], settings).Arrangements);
            return arrangement.Levels[^1];
        }
        finally
        {
            BestEffortDelete.File(path);
        }
    }
}
