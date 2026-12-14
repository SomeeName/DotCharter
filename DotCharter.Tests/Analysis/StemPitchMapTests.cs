using DotCharter.Analysis.Features;

namespace DotCharter.Tests.Analysis;

/// <summary>
///     #1640: the stem pitch lane's map and marks over synthetic plucks. Each played note's rise is drawn on its own
///     row within 10 ms of its chart note, the coarser levels keep the loudest of their cells, and the marks are the stem
///     checks' verdicts: another pitch, a chart note with no pluck, and a pluck with no chart note.
/// </summary>
public sealed class StemPitchMapTests
{
    private const int Rate = AnalysisTestSignals.SampleRate;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Each_note_rises_on_its_own_row_within_ten_ms_of_its_chart_note()
    {
        int[] played = [40, 45, 43, 47, 33];
        var track = StemPitchTrack.Analyze(StemNoteCheckTests.Plucks(played), Rate, ct: Ct);
        var map = StemPitchMap.From(track, Ct);

        for (var i = 0; i < played.Length; i++)
        {
            var at = StemNoteCheckTests.At(i);
            var midi = played[i];

            // The note is the loudest row a little after its start.
            var strongest = map.StrongestMidi(0, map.CellAt(0, at + 60));
            Assert.InRange(strongest, midi - 1, midi + 1);

            // Its rise (the first cell within 6 dB of its loudest) is drawn where the chart note starts.
            var top = 0;
            for (var c = map.CellAt(0, at - 300); c <= map.CellAt(0, at + 300); c++) top = Math.Max(top, map.Value(0, c, midi));
            var rise = map.CellAt(0, at - 300);
            while (map.Value(0, rise, midi) < top - 32) rise++;
            Assert.InRange(map.CellStartMs(0, rise) + map.HopMs / 2 - at, -10, 10);
        }
    }

    [Fact]
    public void A_coarser_level_keeps_the_loudest_of_its_two_cells()
    {
        var map = StemPitchMap.From(StemPitchTrack.Analyze(StemNoteCheckTests.Plucks([45]), Rate, ct: Ct), Ct);

        Assert.True(map.LevelCount > 3);
        for (var c = 0; c < map.CellCount(1); c++)
        {
            var below = Math.Max(map.Value(0, 2 * c, 45), map.Value(0, Math.Min(2 * c + 1, map.CellCount(0) - 1), 45));
            Assert.Equal(below, map.Value(1, c, 45));
        }

        Assert.Equal(2 * map.CellMs(0), map.CellMs(1));
        Assert.Equal(0, map.LevelFor(1.0));
        Assert.True(map.LevelFor(0.01) > 0);
    }

    [Fact]
    public void The_marks_are_the_stem_checks_wrong_pitch_missing_pluck_and_extra_pluck()
    {
        int[] played = [40, 45, 43, 47, 40];
        var stem = StemAnalysis.Analyze(StemNoteCheckTests.Plucks(played), Rate, ct: Ct);
        List<StemLaneNote> chart =
        [
            Note(0, 40),
            Note(1, 45),
            Note(2, 44), // the stem plays G2 (43) here
            Note(3, 47),
            new(StemNoteCheckTests.At(3) + 250, StemNoteCheckTests.At(3) + 350, 47, [], false) // re-plucks the ringing B2: no pluck there
            // the last pluck (E2) has no chart note
        ];

        var marks = StemPitchMarks.Find(stem, chart, cancellationToken: Ct);

        var wrong = Assert.Single(marks, m => m.Kind == StemPitchMarkKind.WrongPitch);
        Assert.Equal((2, 44, 43), (wrong.Note, wrong.Midi, wrong.HeardMidi));
        Assert.Equal(StemNoteCheckTests.At(2), wrong.Ms);

        var missing = Assert.Single(marks, m => m.Kind == StemPitchMarkKind.NoPluck);
        Assert.Equal(4, missing.Note);

        var extra = Assert.Single(marks, m => m.Kind == StemPitchMarkKind.ExtraPluck);
        Assert.Equal((-1, 40), (extra.Note, extra.Midi));
        Assert.InRange(extra.Ms - StemNoteCheckTests.At(4), -40, 40);
        Assert.Equal(marks.OrderBy(m => m.Ms).Select(m => m.Ms), marks.Select(m => m.Ms));
    }

    [Fact]
    public void A_legato_note_with_no_pluck_gets_no_mark()
    {
        var stem = StemAnalysis.Analyze(StemNoteCheckTests.Plucks([40, 45]), Rate, ct: Ct);
        List<StemLaneNote> chart = [Note(0, 40), Note(1, 45), new(StemNoteCheckTests.At(1) + 250, StemNoteCheckTests.At(1) + 400, 47, [], true)];

        Assert.DoesNotContain(StemPitchMarks.Find(stem, chart, cancellationToken: Ct), m => m.Kind == StemPitchMarkKind.NoPluck);
    }

    private static StemLaneNote Note(int i, int midi) => new(StemNoteCheckTests.At(i), StemNoteCheckTests.At(i) + 400, midi, [], false);
}
