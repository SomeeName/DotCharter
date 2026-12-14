using DotCharter.Analysis.Form;

namespace DotCharter.Tests.Analysis;

/// <summary>The song form arithmetic: patterns per measure, repeated passages and suggested section starts (#1368).</summary>
public sealed class SongFormAnalyzerTests
{
    [Fact]
    public void Measures_that_play_the_same_in_every_arrangement_share_a_pattern()
    {
        int[][] content = [[1, 2, 1, 0], [5, 5, 5, 0]];

        Assert.Equal([1, 2, 1, 0], SongFormAnalyzer.Patterns(content, 4));
    }

    [Fact]
    public void A_passage_that_comes_back_is_one_repeat_and_no_copy_overlaps_its_original()
    {
        // A B C D | E F G H | A B C D | I I I I
        int[] patterns = [1, 2, 3, 4, 5, 6, 7, 8, 1, 2, 3, 4, 9, 9, 9, 9];

        var repeats = SongFormAnalyzer.Repeats(patterns);

        Assert.Equal([new SongFormRepeat(0, 8, 4), new SongFormRepeat(12, 14, 2)], repeats);
    }

    [Fact]
    public void A_loudness_jump_suggests_a_start_at_its_bar_line_only()
    {
        var quietThenLoud = Enumerable.Range(0, 16).Select(m => m < 8 ? -40.0 : -10.0).ToArray();
        var flat = Enumerable.Repeat(-20.0, 16).ToArray();

        var starts = SongFormAnalyzer.Boundaries([flat, quietThenLoud], 16, []);

        var start = Assert.Single(starts);
        Assert.Equal(8, start.Measure);
        Assert.Equal(30, start.LoudnessChangeDb);
        Assert.Equal(1, start.Score);
        Assert.False(start.RepeatEdge);
    }

    [Fact]
    public void Without_stems_the_long_repeats_still_suggest_starts()
    {
        var starts = SongFormAnalyzer.Boundaries([], 16, [new SongFormRepeat(0, 8, 4)]);

        Assert.Equal([4, 8, 12], starts.Select(s => s.Measure));
        Assert.All(starts, s => Assert.True(s.RepeatEdge));
    }

    [Fact]
    public void Loudness_frames_read_a_full_scale_square_wave_as_zero_db_and_silence_as_the_floor()
    {
        const int rate = 8000;
        var samples = new short[rate * 2];
        for (var i = 0; i < rate; i++) samples[i] = i % 2 == 0 ? short.MaxValue : short.MinValue;

        var frames = LoudnessFrames.FromPcm(samples, 1, rate);

        Assert.Equal(40, frames.Count);
        Assert.InRange(frames.Db(0, 1000), -0.01, 0.01);
        Assert.Equal(SongFormAnalyzer.SilenceDb, frames.Db(1000, 2000));
        Assert.Equal(SongFormAnalyzer.SilenceDb, frames.Db(5000, 6000));
    }
}
