using DotCharter.Services.Audio.LivePlay;

namespace DotCharter.Tests.Services.Audio.LivePlay;

/// <summary>
///     <see cref="LivePassReport" />: the text a finished loop pass leaves on the
///     HUD — the summary, the mistake-replay lines and the monitor's PASS line.
///     How the view model routes it is pinned by <c>PassBoundaryReviewTests</c>.
/// </summary>
public sealed class LivePassReportTests
{
    [Fact]
    public void Summary_fills_the_pass_number_and_the_accuracy_in_percent()
    {
        var summary = LivePassReport.Summary("Pass {0}: {1}%", passCount: 3, passAccuracy: 0.5);

        Assert.Equal(string.Format("Pass {0}: {1}%", 3, 50.0), summary);
    }

    [Fact]
    public void Summary_rounds_the_accuracy_to_one_decimal()
    {
        var summary = LivePassReport.Summary("{1}", passCount: 1, passAccuracy: 0.87654);

        Assert.Equal($"{87.7}", summary);
    }

    [Fact]
    public void Miss_lines_keep_the_session_order_and_stop_at_the_cap()
    {
        LivePlayMissInfo[] misses = [new(1_000, "E2"), new(62_500, "A2"), new(70_000, "D3")];

        var lines = LivePassReport.MissLines(misses, cap: 2);

        Assert.Equal(
        [
            $"{LiveMonitorText.TimeLabel(1_000)}  E2",
            $"{LiveMonitorText.TimeLabel(62_500)}  A2"
        ], lines);
    }

    [Fact]
    public void Miss_lines_are_empty_for_a_clean_pass() => Assert.Empty(LivePassReport.MissLines([], cap: 8));

    [Fact]
    public void Monitor_line_names_the_pass_and_adds_the_speed_step_only_when_the_ladder_moved()
    {
        var tick = new LivePlayTickResult { PassAccuracy = 0.75, PassJudged = 12 };
        var steady = LivePassReport.MonitorLine(4_000, passCount: 2, tick);

        tick.SpeedChange = 0.9;
        var stepped = LivePassReport.MonitorLine(4_000, passCount: 2, tick);

        var expected = $"{LiveMonitorText.TimeTag(4_000)} PASS 2  {75.0:0.0}%  judged 12";
        Assert.Equal(expected, steady);
        Assert.Equal(expected + $"  -> speed {90.0:0}%", stepped);
    }
}
