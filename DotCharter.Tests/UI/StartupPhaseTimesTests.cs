using DotCharter.UI;

namespace DotCharter.Tests.UI;

/// <summary>
///     The two startup lines. <c>StartupPhases:</c> is a stable contract: the env-gated startup perf
///     gate and the release launch smoke parse it, so its keys and order may only be extended.
/// </summary>
public sealed class StartupPhaseTimesTests
{
    private static readonly StartupPhaseTimes Times = new(10, 20, 50, 60) { WindowCtorMs = 100, WindowConstructedMs = 130 };

    [Fact]
    public void ThePhaseLine_KeepsItsKeysAndDifferences()
    {
        var line = Times.PhasesLine(200, 300);

        Assert.StartsWith(
            "StartupPhases: di=10 services=20 vmGraph=30 keybinds=10 windowCtor=40 bind=30 windowConstructed=130 " +
            "opened=200 interactive=300 r2r=",
            line, StringComparison.Ordinal);
        Assert.Matches(@" gc=\w+ gc0=\d+ gc1=\d+ gc2=\d+$", line);
    }

    [Fact]
    public void TheStartupLine_SaysEachPhaseInMilliseconds()
    {
        Assert.Equal(
            "Startup: DI build 10 ms, services wired 20 ms, view-model graph 30 ms, keybinds 10 ms, " +
            "window ctor 40 ms, data-context bind 30 ms, window constructed at 130 ms.",
            Times.StartupLine());
    }
}
