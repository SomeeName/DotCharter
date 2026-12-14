using DotCharter.Services.Editing.Maintenance;

namespace DotCharter.Tests.Services.Editing.Maintenance;

/// <summary>#1456: the rule behind Put the first beat at, and the new-project silence that shares it.</summary>
public sealed class FirstBeatPlacementTests
{
    private const double Measure = 2000; // 4/4 at 120 BPM

    [Fact]
    public void A_first_beat_before_the_target_gets_the_difference_padded_in_front()
    {
        var plan = FirstBeatPlacement.Plan(9630, 10000, Measure, 0);

        Assert.Equal(FirstBeatMove.Pad, plan.Move);
        Assert.Equal(370, plan.LeadingMs, 6);
        Assert.Equal(0, plan.Measures);
    }

    [Fact]
    public void A_first_beat_after_the_target_has_known_silence_cut_off()
    {
        // The issue's example: a new project padded with 10 s, beats detected from 10.37 s.
        var plan = FirstBeatPlacement.Plan(10370, 10000, Measure, 10000);

        Assert.Equal(FirstBeatMove.Trim, plan.Move);
        Assert.Equal(-370, plan.LeadingMs, 6);
        Assert.Equal(0, plan.Measures);
    }

    [Theory]
    [InlineData(10370, 10000, 0, 1, 1630)] // no silence the app added: never cut
    [InlineData(10370, 10000, 200, 1, 1630)] // not enough of it
    [InlineData(15000, 10000, 0, 3, 1000)] // 5 s too late: 3 measures, 1 s of padding
    [InlineData(14000, 10000, 0, 2, 0)] // exactly two measures: nothing to pad
    public void A_cut_that_would_reach_the_music_adds_whole_measures_instead(double first, double target, double silent,
        int measures, double pad)
    {
        var plan = FirstBeatPlacement.Plan(first, target, Measure, silent);

        Assert.Equal(FirstBeatMove.AddMeasures, plan.Move);
        Assert.Equal(measures, plan.Measures);
        Assert.Equal(pad, plan.LeadingMs, 6);
        // The earliest new bar line lands on the target.
        Assert.Equal(target, first + plan.LeadingMs - plan.Measures * Measure, 6);
    }

    [Theory]
    [InlineData(10000)]
    [InlineData(10000.4)]
    [InlineData(9999.6)]
    public void A_first_beat_already_on_the_target_changes_nothing(double first) =>
        Assert.Equal(FirstBeatMove.None, FirstBeatPlacement.Plan(first, 10000, Measure, 10000).Move);

    [Theory]
    [InlineData(true, 10, 10)]
    [InlineData(true, 2.5, 2.5)]
    [InlineData(true, -3, 0)]
    [InlineData(false, 10, 0)]
    public void A_new_project_is_padded_so_its_first_beat_lands_on_the_default(bool pad, double seconds, double expected) =>
        Assert.Equal(expected, FirstBeatPlacement.NewProjectLeadingSeconds(pad, seconds), 9);

    /// <summary>New project creation reads its leading silence from the shared rule, not a copy of it.</summary>
    [Fact]
    public void New_project_creation_uses_the_shared_rule()
    {
        var source = File.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "DotCharter.Services", "Session", "NewProjectCreator.cs"));

        Assert.Contains("FirstBeatPlacement.NewProjectLeadingSeconds(appConfig.PadSilenceOnNewProject", source);
        Assert.DoesNotContain("Math.Max(0, appConfig.LeadingSilenceSeconds)", source);
        Assert.Contains("GenerateInitialBeats(editor.Beats, state.TotalAudioLengthMs, transport.Bpm, leadingMs)", source);
    }
}
