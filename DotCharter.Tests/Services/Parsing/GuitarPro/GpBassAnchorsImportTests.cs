using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Services.Parsing.GuitarPro;

/// <summary>
///     A tab-imported bass keeps one hand position for as long as its notes fit
///     it: a run that climbs 5, 7, 9, 11, 13 and a bar that plays 9, 8, 7, 6, 7
///     get an anchor per hand position, not one per note.
/// </summary>
public sealed class GpBassAnchorsImportTests
{
    private static ChartLevel Import(params FxMeasure[] bars)
    {
        var path = LegacyGpFixtureBuilder.WriteFile("5.00", bars, trackName: "Bass", stringCount: 4,
            tuningHighFirst: [43, 38, 33, 28]);
        try
        {
            var importer = new GpImporter(TestChordNaming.Policy);
            var tracks = importer.GetAvailableTracks(path);
            var arr = importer.ImportTracks(path, tracks.Select(t => t.Id).ToList()).Single();
            return arr.Levels.Single();
        }
        finally
        {
            BestEffortDelete.File(path);
        }
    }

    private static FxMeasure Bar(params FxBeat[] beats) => new FxMeasure().AddVoice(beats);

    // Eighth notes on the D string, one per fret given; 0 is an eighth rest.
    private static FxMeasure Eighths(params int[] frets) =>
        Bar([.. frets.Select(f => f == 0 ? FxBeat.RestBeat(1) : FxBeat.Note(1, 3, f))]);

    private static string Describe(ChartLevel level) =>
        string.Join(", ", level.Anchors.OrderBy(a => a.Position).Select(a => $"{a.Position.DoubleValue:0.##}:{a.Fret}"));

    [Fact]
    public void ClimbingRun_MovesOnlyWhenANoteLeavesThePosition()
    {
        // 5 7 | 9 11 | 13 12 14 12 ...: the hand plays 5 and 7 from 5, 9 and 11 from 9,
        // and the rest from 11 or 12. Without the landing rules every note of the climb re-planted
        // the anchor (5, 7, 9, 11, 12).
        var level = Import(Eighths(5, 5, 7, 9, 11, 13, 12, 14), Eighths(12, 14, 12, 12, 0, 0, 0, 0));

        Assert.True(level.Anchors.Count <= 3, Describe(level));
        Assert.DoesNotContain(level.Anchors, a => a.Fret == 7);
    }

    [Fact]
    public void OneFretDip_IsNotTakenStraightBackUp()
    {
        // 9 9 8 7 | 6 7 7 7 ...: the hand moves down one fret for the 6, and every
        // later note fits there, so it stays at 6 instead of going back to 7.
        var level = Import(Eighths(9, 9, 8, 7, 6, 7, 7, 7), Eighths(7, 9, 7, 7, 7, 0, 0, 0));

        var frets = level.Anchors.OrderBy(a => a.Position).Select(a => a.Fret).ToList();
        var dip = frets.IndexOf(6);
        Assert.True(dip >= 0, Describe(level));
        Assert.Equal(dip, frets.Count - 1);
    }

    // One eighth-note slot: (string index, fret), or null for a rest.
    private static FxMeasure Slots(params (int String, int Fret)?[] slots) =>
        Bar([.. slots.Select(s => s is { } n ? FxBeat.Note(1, n.String, n.Fret) : FxBeat.RestBeat(1))]);

    [Fact]
    public void BarThatFitsOnePosition_IsNotSplitIntoSevenSixSeven()
    {
        // A low run (4 3 2), then 9 9 8 7 6 7 7 7 | 7 7 9 7 9 9 11 11: every note up to
        // the first 11 sits in the box 6-9, so the hand plants once on 6.
        var level = Import(
            Slots((2, 11), null, null, null, null, (3, 4), (3, 3), (3, 2)),
            Slots((3, 9), (2, 9), (2, 8), null, (2, 7), (2, 6), (3, 7), (3, 7)),
            Slots((2, 7), (2, 7), (2, 9), (3, 7), (3, 9), (3, 9), (3, 11), (3, 11)),
            Slots((2, 11), (1, 11), (1, 13), (0, 11), (0, 13), (1, 11), (1, 13), null));

        Assert.True(!level.Anchors.Any(a => a.Fret == 7 && a.Position.DoubleValue is > 4.5 and < 8.0), Describe(level));
        Assert.True(level.Anchors.Count(a => a.Position.DoubleValue is >= 4.0 and < 8.0) == 1, Describe(level));
    }
}
