using System.Globalization;
using DotCharter.Tests.Services.State;
using DotCharter.Presentation;
using DotCharter.Services.Editing;

namespace DotCharter.Tests.Services.Editing.Maintenance;

/// <summary>
///     Moving the WHOLE beat grid (#1173, Shift+drag on a beat): the Align beat grid
///     move after one shared 0:00 check. No beat spacing changes, every note keeps
///     its time, the move is one undo step, and a move that would put the first beat
///     before 0:00 stops there and says so.
/// </summary>
public sealed class MoveBeatGridTests
{
    private CommandResult? _last;

    /// <summary>The status line the last command's result reads as (#1667: the caller shows it).</summary>
    private string StatusText() => CommandResultText.Format(_last!, FakeLocalization.English());

    /// <summary>The harness grid (32 beats, 500 ms apart) starts this late, so earlier moves have room.</summary>
    private const double StartMs = 4000;

    [Fact]
    public void MovingEarlier_KeepsEverySpacingAndEveryNoteTime()
    {
        var h = Build();
        var project = h.State.ActiveProject!;
        var spacing = Spacing(project.Beats);
        var times = NoteTimes(h);

        Assert.True((_last = h.Maintenance.MoveBeatGrid(-2500)).Succeeded);

        Assert.Equal(StartMs - 2500, project.Beats[0].Time, 6);
        Assert.Equal(spacing, Spacing(project.Beats), new Within(1e-6));
        Assert.Equal(times, NoteTimes(h), new Within(1.0));
        Assert.Contains(1.5.ToString("0.000", CultureInfo.CurrentCulture), StatusText(), StringComparison.Ordinal);
    }

    [Fact]
    public void APastZeroMove_StopsWithTheFirstBeatAt0_AndSaysSo()
    {
        var h = Build();
        var project = h.State.ActiveProject!;
        var count = project.Beats.Count;
        var spacing = Spacing(project.Beats);
        var times = NoteTimes(h);

        Assert.True((_last = h.Maintenance.MoveBeatGrid(-9000)).Succeeded);

        Assert.Equal(0, project.Beats[0].Time, 6);
        Assert.Equal(count, project.Beats.Count);
        Assert.Equal(spacing, Spacing(project.Beats), new Within(1e-6));
        Assert.Equal(times, NoteTimes(h), new Within(1.0));
        Assert.Equal(FakeLocalization.English()["Status_BeatGridMoveClamped"], StatusText());
    }

    [Fact]
    public void AGridAlreadyAt0_DoesNotMoveEarlier_AndSaysWhy()
    {
        var h = new ChartPowerToolsTests.Harness();

        Assert.False((_last = h.Maintenance.MoveBeatGrid(-300)).Succeeded);

        Assert.False(h.History.CanUndo);
        Assert.Equal(0, h.State.ActiveProject!.Beats[0].Time);
        Assert.Equal(FakeLocalization.English()["Status_BeatGridMoveClamped"], StatusText());
    }

    [Fact]
    public void OneUndo_PutsTheGridAndEveryPositionBack()
    {
        var h = Build();
        var project = h.State.ActiveProject!;
        var before = ChartProjectCloner.Clone(project);

        Assert.True((_last = h.Maintenance.MoveBeatGrid(-3000)).Succeeded);
        h.History.Undo();

        Assert.False(h.History.CanUndo);
        var diffs = ModelGraphWalker.Compare(before, project, "project");
        Assert.True(diffs.Count == 0, "undo left these behind:\n" + string.Join("\n", diffs));
    }

    [Fact]
    public void ALockedBeatMap_IsRefused()
    {
        var h = Build();
        h.State.ActiveProject!.IsBeatMapLocked = true;

        Assert.False((_last = h.Maintenance.MoveBeatGrid(-1000)).Succeeded);

        Assert.False(h.History.CanUndo);
        Assert.Equal(StartMs, h.State.ActiveProject!.Beats[0].Time);
        Assert.Equal(FakeLocalization.English()["Status_BeatMapLocked"], StatusText());
    }

    [Theory]
    [InlineData(-1000, -1000, false)]
    [InlineData(-4000, -4000, false)]
    [InlineData(-4001, -4000, true)]
    [InlineData(25000, 25000, false)]
    public void TheSharedCheck_CutsOnlyAMovePast0(double requested, double expected, bool clamped)
    {
        var beats = new List<BeatMarker> { new() { Time = 4000 }, new() { Time = 4500 } };

        var result = BeatGridShift.LimitAtZero(beats, requested);

        Assert.Equal((expected, clamped), result);
    }

    /// <summary>The power-tools harness with its grid (and the notes on it) starting at <see cref="StartMs" />.</summary>
    internal static ChartPowerToolsTests.Harness Build()
    {
        var h = new ChartPowerToolsTests.Harness();
        foreach (var beat in h.State.ActiveProject!.Beats) beat.Time += StartMs;
        return h;
    }

    internal static List<double> NoteTimes(ChartPowerToolsTests.Harness h)
    {
        var project = h.State.ActiveProject!;
        return project.Arrangements[0].Levels[0].Notes.Select(n => n.Position.GetPositionMs(project.Beats)).ToList();
    }

    internal static List<double> Spacing(IList<BeatMarker> beats) =>
        beats.Skip(1).Select((beat, i) => beat.Time - beats[i].Time).ToList();

    internal sealed class Within(double tolerance) : IEqualityComparer<double>
    {
        public bool Equals(double x, double y) => Math.Abs(x - y) <= tolerance;

        public int GetHashCode(double obj) => 0;
    }
}
