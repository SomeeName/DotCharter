using DotCharter.Presentation.Screens.PlayMode;

namespace DotCharter.Tests.Presentation.PlayMode;

/// <summary><see cref="RunSideEffects" /> without a play-mode view model: the
/// once-per-chain snapshot, the apply, and the restore on every exit.</summary>
public sealed class PlayModeRunSideEffectsTests
{
    private readonly FakeTransport _transport = new()
    {
        InputPitchShiftSemis = -1, PitchShift = 0.5, PlaybackSpeed = 0.9,
    };

    private readonly FakeJudge _judge = new();
    private readonly FakeMutes _mutes = new();
    private readonly ProjectState _state = new() { HighwayScrollSpeed = 1.3 };
    private int _toneRunsEnded;

    private RunSideEffects Create(IRunTransport? transport = null) =>
        new(transport ?? _transport, _judge, _mutes, _state, () => _toneRunsEnded++);

    private static RunAudioSettings Run(int drop = 0, int transpose = 0, double speed = 0.7, double scroll = 2.0,
        Arrangement? arrangement = null) =>
        new(new RunPitch(drop, transpose), speed, scroll, Metronome: true, Claps: true, MuteMyInstrument: true, arrangement);

    [Fact]
    public void Apply_WritesTheRunsValues()
    {
        var effects = Create();

        effects.Apply(Run(drop: -2, transpose: 3));

        Assert.True(effects.IsApplied);
        Assert.Equal(-2, _transport.InputPitchShiftSemis);
        Assert.Equal(3, _transport.PitchShift);
        Assert.Equal(3, _judge.TransposeSemitones);
        Assert.Equal(0.7, _transport.PlaybackSpeed);
        Assert.Equal(2.0, _state.HighwayScrollSpeed, 3);
        Assert.True(_transport.GameplayMetronomeActive);
        Assert.True(_transport.GameplayClapsActive);
        Assert.Equal(1, _mutes.Applied);
    }

    [Fact]
    public void Restore_PutsBackWhatTheChainFound()
    {
        var effects = Create();
        effects.Apply(Run(drop: -2, transpose: 3));

        effects.Restore();

        Assert.False(effects.IsApplied);
        Assert.Equal(-1, _transport.InputPitchShiftSemis);
        Assert.Equal(0.5, _transport.PitchShift);
        Assert.Equal(0, _judge.TransposeSemitones);
        Assert.Equal(0.9, _transport.PlaybackSpeed);
        Assert.Equal(1.3, _state.HighwayScrollSpeed, 3);
        Assert.False(_transport.GameplayMetronomeActive);
        Assert.False(_transport.GameplayClapsActive);
        Assert.Equal(1, _mutes.Restored);
        Assert.Equal(1, _toneRunsEnded);
    }

    [Fact]
    public void ASecondApplyOfTheChain_KeepsTheFirstSnapshot()
    {
        var effects = Create();
        effects.Apply(Run(speed: 0.7, scroll: 2.0));

        // Retry / Restart: the previous run's values are still applied here.
        effects.Apply(Run(speed: 0.6, scroll: 2.5));
        effects.Restore();

        Assert.Equal(0.9, _transport.PlaybackSpeed);
        Assert.Equal(1.3, _state.HighwayScrollSpeed, 3);
    }

    [Fact]
    public void ALaterRunWithoutATranspose_PutsTheSongBack()
    {
        var effects = Create();
        effects.Apply(Run(transpose: 3));

        effects.Apply(Run(transpose: 0));

        Assert.Equal(0.5, _transport.PitchShift);
        Assert.Equal(0, _judge.TransposeSemitones);
    }

    [Fact]
    public void AnInputShiftTheChainNeverApplied_IsLeftAlone()
    {
        var effects = Create();
        effects.Apply(Run(drop: 0));
        _transport.InputPitchShiftSemis = -4; // the player's own pedal, changed mid-chain

        effects.Restore();

        Assert.Equal(-4, _transport.InputPitchShiftSemis);
    }

    [Fact]
    public void RestoreWithNothingApplied_TouchesNoTransportValue()
    {
        var effects = Create();

        effects.Restore();

        Assert.Equal(0.9, _transport.PlaybackSpeed);
        Assert.Equal(1.3, _state.HighwayScrollSpeed, 3);
        // The stems and the rig are always handed back: both are idempotent.
        Assert.Equal(1, _mutes.Restored);
        Assert.Equal(1, _toneRunsEnded);
    }

    [Fact]
    public void RestoreTwice_RestoresOnce()
    {
        var effects = Create();
        effects.Apply(Run());
        effects.Restore();
        _transport.PlaybackSpeed = 0.5;
        _state.HighwayScrollSpeed = 3.0;

        effects.Restore();

        Assert.Equal(0.5, _transport.PlaybackSpeed);
        Assert.Equal(3.0, _state.HighwayScrollSpeed, 3);
    }

    private sealed class FakeTransport : IRunTransport
    {
        public int InputPitchShiftSemis { get; set; }
        public double PitchShift { get; set; }
        public double PlaybackSpeed { get; set; }
        public bool GameplayMetronomeActive { get; set; }
        public bool GameplayClapsActive { get; set; }
    }

    private sealed class FakeJudge : IRunJudgeTranspose
    {
        public int TransposeSemitones { get; set; }
    }

    private sealed class FakeMutes : IRunBackingMutes
    {
        public int Applied { get; private set; }
        public int Restored { get; private set; }

        public void ApplyMutes(bool muteMyInstrument, Arrangement? arrangement) => Applied++;

        public void RestoreMutes() => Restored++;
    }
}
