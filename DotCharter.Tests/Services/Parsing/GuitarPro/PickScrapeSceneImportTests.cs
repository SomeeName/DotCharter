using DotCharter.Services.Parsing.GuitarPro;

namespace DotCharter.Tests.Services.Parsing.GuitarPro;

/// <summary>
///     The import facts the GPU pick-scrape render test starts from (#1775), checked in the default gate:
///     the chart keeps every scrape as the pick-scrape mark with an unpitched slide, ignored, never muted,
///     and the Rocksmith view of it is the convention (tap, tremolo, unpitched slide, ignore, no mute).
/// </summary>
public class PickScrapeSceneImportTests
{
    /// <summary>The first bars, then an A5 at fret 5 and a dead low E scraped up for a quarter (beat 13).</summary>
    internal static string Scene() => PickScrapeScenes.Gpif(
    [
        .. PickScrapeScenes.Shinbatsu(),
        [
            new("Quarter", [new(0, 5), new(1, 7)]), new("Quarter", [new(0, 0, GpPickScrape.UpFlag)]),
            new("Half", [])
        ]
    ]);

    /// <summary>Asserts the imported scene's scrapes; shared with the GPU render test.</summary>
    internal static void AssertImportedScrapes(Arrangement arrangement)
    {
        var level = arrangement.Levels[0];
        var scrapeChords = level.Chords.Where(GpPickScrape.IsScrapeChord).ToList();
        Assert.Equal(new[] { 4, 5, 6, 8 }, scrapeChords.Select(c => c.Position.BeatId).ToArray());
        Assert.All(scrapeChords, c => Assert.True(c.Ignore));
        var up = Assert.Single(level.Notes, n => n.Ignore);
        Assert.Equal((13, 12, 24), (up.Position.BeatId, up.Fret, up.SlideTo!.Value));
        var sounds = scrapeChords.SelectMany(c => c.ChordNotes).Cast<IGuitarSound>().Append(up).ToList();
        Assert.All(sounds, n => Assert.Equal((true, true, MuteType.None), (n.PickScrape, n.UnpitchedSlide, n.Mute)));
        Assert.All(sounds, n => Assert.Equal((HopoType.Tap, true), (RocksmithMarks.Hopo(n), RocksmithMarks.Tremolo(n))));
        Assert.All(scrapeChords.Where(c => c.Position.BeatId is 4 or 5 or 6).SelectMany(c => c.ChordNotes),
            n => Assert.Equal((24, 18), (n.Fret, n.SlideTo!.Value)));
        Assert.All(scrapeChords.Single(c => c.Position.BeatId == 8).ChordNotes,
            n => Assert.Equal((24, 12), (n.Fret, n.SlideTo!.Value)));
    }

    [Fact]
    public void ImportedPickScrapes_AreMarkedUnmutedAndReadAsTapTremoloInRocksmith()
        => AssertImportedScrapes(PickScrapeScenes.Import(Scene()));
}
