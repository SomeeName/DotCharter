using DotCharter.Analysis.Features;

namespace DotCharter.Tests.Analysis;

/// <summary>
///     The stem's plucks against the chart on a synthetic stem: each note's pluck and its offset, the drift summary, an
///     extra re-pluck inside a long chart note (marked as such), and chart notes with no pluck (same pitch as the note
///     before, or unexplained).
/// </summary>
public sealed class StemGapFinderTests
{
    private const int Rate = AnalysisTestSignals.SampleRate;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Each_note_finds_its_pluck_and_offset_and_a_note_with_no_pluck_finds_none()
    {
        int[] played = [40, 45, 43, 47, 40, 45];
        var stem = StemAnalysis.Analyze(StemNoteCheckTests.Plucks(played), Rate, ct: Ct);
        var plucks = stem.Plucks(0, 5000);

        for (var i = 0; i < played.Length; i++)
        {
            var pluck = StemPlucks.Nearest(plucks, StemNoteCheckTests.At(i) + 30); // each chart note 30 ms late
            Assert.NotNull(pluck);
            Assert.InRange(pluck.Value.TimeMs - (StemNoteCheckTests.At(i) + 30), -40, -20);
        }

        Assert.Null(StemPlucks.Nearest(plucks, StemNoteCheckTests.At(2) + 250));
    }

    [Fact]
    public void Drift_is_the_median_offset_per_forty_seconds()
    {
        var drift = StemPlucks.Drift([(10_000, 5), (20_000, 7), (30_000, 100), (50_000, 20), (60_000, 22), (70_000, 24), (75_000, 30)]);

        Assert.Equal(2, drift.Count);
        Assert.Equal((0, 40_000, 3, 7), (drift[0].FromMs, drift[0].ToMs, drift[0].Plucks, drift[0].MedianOffsetMs));
        Assert.Equal((40_000, 80_000, 4, 23), (drift[1].FromMs, drift[1].ToMs, drift[1].Plucks, drift[1].MedianOffsetMs));
    }

    [Fact]
    public void A_re_pluck_inside_a_held_note_and_notes_with_no_pluck_are_found()
    {
        var audio = new float[5 * Rate];
        AnalysisTestSignals.AddPluck(audio, 0.25, StemPitchTrack.Hz(40), 2.0);
        AnalysisTestSignals.AddPluck(audio, 1.25, StemPitchTrack.Hz(40), 1.0); // the chart holds one long E2
        AnalysisTestSignals.AddPluck(audio, 2.5, StemPitchTrack.Hz(45), 1.5);
        var stem = StemAnalysis.Analyze(audio, Rate, ct: Ct);
        List<StemChartNote> notes =
        [
            new(250, 2250, 40, false),
            new(2500, 2700, 45, false),
            new(2750, 3000, 45, false), // the stem holds the A2: a likely re-pluck of one held note
            new(3250, 3400, 38, false), // nothing explains it
            new(3500, 3600, 50, true) // a hammer-on: no pluck expected
        ];

        var gaps = StemGapFinder.Find(stem, notes, 0, 5000);

        var extra = Assert.Single(gaps.Extra);
        Assert.InRange(extra.Ms, 1240, 1265);
        Assert.Equal(0, extra.HeldBy);
        Assert.Equal(40, extra.HeardMidi);
        Assert.Equal([(2, StemMissingPluckKind.SamePitch), (3, StemMissingPluckKind.Unexplained), (4, StemMissingPluckKind.Legato)],
            gaps.Missing.Select(m => (m.Note, m.Kind)));
    }

    [Fact]
    public void A_pluck_outside_every_note_is_extra_and_not_held()
    {
        var audio = new float[3 * Rate];
        AnalysisTestSignals.AddPluck(audio, 0.25, StemPitchTrack.Hz(40), 0.6);
        AnalysisTestSignals.AddPluck(audio, 1.5, StemPitchTrack.Hz(43), 1.0);
        var stem = StemAnalysis.Analyze(audio, Rate, ct: Ct);

        var gaps = StemGapFinder.Find(stem, [new StemChartNote(250, 500, 40, false)], 0, 3000);

        var extra = Assert.Single(gaps.Extra);
        Assert.Null(extra.HeldBy);
        Assert.Equal(43, extra.HeardMidi);
        Assert.Empty(gaps.Missing);
    }
}
