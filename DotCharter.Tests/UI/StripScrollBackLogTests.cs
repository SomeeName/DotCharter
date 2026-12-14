using DotCharter.UI.Views.Editor.InspectorV3;

namespace DotCharter.Tests.UI;

/// <summary>
///     The Song strip's scroll-back log (#1821): one Input line per jump back that names the call chain, at most one line
///     every two seconds, and nothing for ordinary small steps back.
/// </summary>
public sealed class StripScrollBackLogTests
{
    [Fact]
    public void AJumpBack_IsLoggedOnce_WithItsSizeAndTheCallChain()
    {
        var (log, logger, _) = NewLog();

        log.Observe(400, 0, 200, 900, thumbHeld: true);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal("INFO", entry.Level);
        Assert.Equal(AppLogCategory.Input, entry.Category);
        Assert.Contains("Song strip scrolled back 400 -> 0 px (view 200, content 900, thumb held True)", entry.Message);
        Assert.Contains("set by: StripScrollBackLogTests." + nameof(AJumpBack_IsLoggedOnce_WithItsSizeAndTheCallChain), entry.Message);
    }

    [Fact]
    public void SmallStepsBack_AndStepsForward_AreNotLogged()
    {
        var (log, logger, _) = NewLog();

        log.Observe(400, 400 - StripScrollBackLog.MinJump + 1, 200, 900, thumbHeld: true);
        log.Observe(0, 400, 200, 900, thumbHeld: true);
        log.Observe(double.NaN, 0, 200, 900, thumbHeld: false);

        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void JumpsInsideTwoSeconds_AreHeldBack_AndCountedInTheNextLine()
    {
        var (log, logger, clock) = NewLog();

        log.Observe(400, 0, 200, 900, thumbHeld: true);
        clock.Advance(TimeSpan.FromSeconds(1));
        log.Observe(400, 0, 200, 900, thumbHeld: true);
        log.Observe(400, 0, 200, 900, thumbHeld: true);
        Assert.Single(logger.Entries);

        clock.Advance(TimeSpan.FromSeconds(1.5));
        log.Observe(300, 0, 200, 900, thumbHeld: false);

        Assert.Equal(2, logger.Entries.Count);
        Assert.Contains("(2 more held back)", logger.Entries[1].Message);
    }

    private static (StripScrollBackLog Log, FakeAppLogger Logger, StepTimeProvider Clock) NewLog()
    {
        var logger = new FakeAppLogger();
        var clock = new StepTimeProvider();
        clock.Advance(TimeSpan.FromMinutes(1));
        return (new StripScrollBackLog("Song strip", line => logger.Info(AppLogCategory.Input, line), clock), logger, clock);
    }
}
