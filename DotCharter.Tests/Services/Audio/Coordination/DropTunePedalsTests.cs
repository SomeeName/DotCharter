using DotCharter.Services.Audio.Coordination;

namespace DotCharter.Tests.Services.Audio.Coordination;

/// <summary>The per-seat drop-tune pedal (#1764): seat 0 is restored, pushed and saved; the others are run state.</summary>
public sealed class DropTunePedalsTests
{
    [Fact]
    public void Seat0_IsRestoredFromTheConfig_AndPushedToTheEngine()
    {
        var config = new FakeConfigurationService();
        config.AppConfig.InputPitchShiftSemis = -20;
        var audio = new FakeAudioPlaybackService();

        var pedals = new DropTunePedals(audio, config);

        Assert.Equal(-12, pedals.Get(0));
        Assert.Equal(-12, audio.InputPitchShiftSemitones);
    }

    [Fact]
    public void Set_ClampsDownOnly_AndSavesSeat0Only()
    {
        var config = new FakeConfigurationService();
        var audio = new FakeAudioPlaybackService();
        var pedals = new DropTunePedals(audio, config);

        Assert.False(pedals.Set(0, 3));
        Assert.Equal(0, pedals.Get(0));
        Assert.False(pedals.Set(0, 0));

        Assert.True(pedals.Set(0, -2));
        Assert.Equal(-2, config.AppConfig.InputPitchShiftSemis);
        Assert.Equal(-2, audio.InputPitchShiftSemitones);

        Assert.True(pedals.Set(1, -5));
        Assert.Equal(-5, pedals.Get(1));
        Assert.Equal(-2, pedals.Get(0));
        Assert.Equal(-2, config.AppConfig.InputPitchShiftSemis);
        Assert.Equal(-2, audio.InputPitchShiftSemitones);
    }

    [Fact]
    public void ResolveSeat_FallsBackToSeat0()
    {
        var pedals = new DropTunePedals(new FakeAudioPlaybackService(), new FakeConfigurationService());

        Assert.Equal(0, pedals.ResolveSeat(null));
        Assert.Equal(0, pedals.ResolveSeat(-1));
        Assert.Equal(0, pedals.ResolveSeat(999));
        Assert.Equal(1, pedals.ResolveSeat(1));
    }
}
