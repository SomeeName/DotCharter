using DotCharter.Services.Audio.Coordination;
using DotCharter.Services.Audio.LivePlay;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;

namespace DotCharter.Tests.Services.Audio.Coordination;

/// <summary>
///     When the next chart tone goes to Rocksmith (#1233): one lead before its change, scaled by the
///     play rate the ticks show, and never left on the game after a seek, a loop wrap or a stop.
///     A fake clock: the test hands in the wall time with every tick.
/// </summary>
public sealed class GameToneLookaheadTests
{
    private const double Tick = 16;
    private static readonly RsToneSchedule Schedule = new("clean", [(4000, "heavy")]);

    [Fact]
    public void Playing_SendsTheNextTone_OneLeadBeforeItsChange()
    {
        var lookahead = new GameToneLookahead();
        var (now, play) = Play(lookahead, 0, 3000, 3780, 1);

        Assert.Equal(new GameToneTarget("clean", false), lookahead.Observe(now, play, Schedule));
        Assert.Equal(new GameToneTarget("heavy", true), lookahead.Observe(now + 48, play + 48, Schedule));   // 3828 + 200 ≥ 4000
        Assert.Equal(new GameToneTarget("heavy", false), lookahead.Observe(now + 224, play + 224, Schedule));
    }

    [Fact]
    public void HalfSpeed_LooksHalfAsFarIntoTheChart()
    {
        var lookahead = new GameToneLookahead();
        var (now, play) = Play(lookahead, 0, 3000, 3880, 0.5);

        Assert.False(lookahead.Observe(now, play, Schedule).Early);   // 3880 + 100 < 4000
        Assert.Equal(new GameToneTarget("heavy", true), lookahead.Observe(now + 80, play + 40, Schedule));   // 3920 + 100 ≥ 4000
    }

    [Fact]
    public void RightAfterAStart_NothingIsSentEarly_UntilTheRateIsKnown()
    {
        var lookahead = new GameToneLookahead();

        Assert.Equal(new GameToneTarget("clean", false), lookahead.Observe(0, 3900, Schedule));
        Assert.Equal(new GameToneTarget("clean", false), lookahead.Observe(16, 3916, Schedule));
    }

    [Fact]
    public void ASeekBackAfterTheEarlySend_AsksForTheToneAtTheNewPlayhead()
    {
        var lookahead = new GameToneLookahead();
        var (now, play) = Play(lookahead, 0, 3000, 3850, 1);
        Assert.True(lookahead.Observe(now, play, Schedule).Early);

        Assert.Equal(new GameToneTarget("clean", false), lookahead.Observe(now + Tick, 1000, Schedule));
    }

    [Fact]
    public void ASeekForwardPastTheChange_IsTheNewTone_NotAnEarlyOne()
    {
        var lookahead = new GameToneLookahead();
        var (now, _) = Play(lookahead, 0, 1000, 1500, 1);

        Assert.Equal(new GameToneTarget("heavy", false), lookahead.Observe(now + Tick, 6000, Schedule));
    }

    [Fact]
    public void NoTicks_AfterTheEarlySend_CountAsAStop_AndAskForThePlayheadTone()
    {
        var lookahead = new GameToneLookahead();
        var (now, play) = Play(lookahead, 0, 3000, 3850, 1);
        Assert.True(lookahead.Observe(now, play, Schedule).Early);

        Assert.True(lookahead.Idle(now + 100, Schedule).Early);   // a late tick is not yet a stop
        Assert.Equal(new GameToneTarget("clean", false), lookahead.Idle(now + GameToneLookahead.StallMs, Schedule));
        Assert.False(lookahead.IsPlaying);
    }

    [Fact]
    public void InsideARepeatingLoop_TheLookaheadWrapsToTheLoopStart()
    {
        var lookahead = new GameToneLookahead();
        var loop = new LivePlayLoop(2000, 3900);
        var (now, play) = Play(lookahead, 0, 3000, 3800, 1, loop);

        // 3,800 + 200 would cross the change at 4,000, but the playhead goes back to 2,000 at 3,900.
        Assert.Equal(new GameToneTarget("clean", false), lookahead.Observe(now + Tick, play + Tick, Schedule, loop));
        // The wrap itself is a jump back, not a stop.
        Assert.Equal(new GameToneTarget("clean", false), lookahead.Observe(now + 2 * Tick, 2000, Schedule, loop));
    }

    [Fact]
    public void ALoopThatEndsAfterTheChange_StillSendsItEarly()
    {
        var lookahead = new GameToneLookahead();
        var loop = new LivePlayLoop(2000, 6000);
        var (now, play) = Play(lookahead, 0, 3000, 3850, 1, loop);

        Assert.Equal(new GameToneTarget("heavy", true), lookahead.Observe(now + Tick, play + Tick, Schedule, loop));
    }

    [Fact]
    public void AToneSectionShorterThanTheLead_IsSkipped_ForTheToneAfterIt()
    {
        var schedule = new RsToneSchedule("clean", [(4000, "heavy"), (4100, "solo")]);
        var lookahead = new GameToneLookahead();
        var (now, play) = Play(lookahead, 0, 3000, 3880, 1, schedule: schedule);

        Assert.Equal(new GameToneTarget("solo", true), lookahead.Observe(now + 80, play + 80, schedule));
    }

    [Fact]
    public void Reset_ForgetsTheRate()
    {
        var lookahead = new GameToneLookahead();
        var (now, play) = Play(lookahead, 0, 3000, 3850, 1);
        lookahead.Reset();

        Assert.Equal(new GameToneTarget("clean", false), lookahead.Observe(now + Tick, play + Tick, Schedule));
    }

    /// <summary>Ticks every 16 ms of wall time from <paramref name="from" /> up to <paramref name="to" /> at <paramref name="rate" />.</summary>
    private static (double Now, double Play) Play(GameToneLookahead lookahead, double now, double from, double to, double rate,
        LivePlayLoop? loop = null, RsToneSchedule? schedule = null)
    {
        var play = from;
        while (play < to)
        {
            lookahead.Observe(now, play, schedule ?? Schedule, loop);
            now += Tick;
            play += Tick * rate;
        }

        return (now, to);
    }
}
