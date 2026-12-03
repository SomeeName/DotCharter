using System.Reflection;
using DotCharter.Tone.Audio;
using JuceSharp;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     The metronome and clap levels survive an engine rebuild: a real engine on
///     the Null device reports the levels the service set before the rebuild, and
///     a calibration hold reaches the new engine too. The behaviour side of
///     <c>EngineRebuildStateReplayTests.TheClickLevels_AreReplayedByTheMasterBusReplay</c>.
/// </summary>
[Collection("NativeEngine")]
public sealed class ClickLevelsRebuildNullDeviceTests : IDisposable
{
    private readonly NullDeviceEnvScope _nullDevice = NullDeviceEnvScope.Enable();

    public void Dispose() => _nullDevice.Dispose();

    private static JuceEngineConfig NullConfig() => new()
    {
        PreferredDriver = AudioDriver.Wasapi,
        OutputTypeName = "Null",
        InputTypeName = "Null",
        SampleRate = 48_000,
        BufferFrames = 512,
        OutputChannels = 2,
        InputChannels = 1,
    };

    private static void Rebuild(JuceAudioPlaybackService svc)
    {
        try
        {
            typeof(JuceAudioPlaybackService)
                .GetMethod("ReplaceEngine", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(svc, [NullConfig()]);
        }
        catch (TargetInvocationException ex) { Assert.Skip($"no null device here: {ex.InnerException?.Message}"); }
    }

    private static (float Metronome, float Clap) Levels(JuceAudioPlaybackService svc)
    {
        var engine = svc.EngineForTesting ?? throw new InvalidOperationException("no engine after the rebuild");
        return (engine.GetClickGain(JuceClickGroup.Metronome), engine.GetClickGain(JuceClickGroup.Clap));
    }

    [Fact]
    public void TheLevels_SetBeforeAndBetweenRebuilds_ReachEachNewEngine()
    {
        using var svc = new JuceAudioPlaybackService(FakeLocalization.English());
        svc.SetClickVolumes(0.25, 0.0);

        Rebuild(svc);
        Assert.Equal((0.25f, 0f), Levels(svc));

        svc.SetClickVolumes(0.5, 0.75);
        Rebuild(svc);
        Assert.Equal((0.5f, 0.75f), Levels(svc));
    }

    [Fact]
    public void AFullClapHold_ReachesARebuiltEngine_AndItsEndGivesTheUserLevelBack()
    {
        using var svc = new JuceAudioPlaybackService(FakeLocalization.English());
        svc.SetClickVolumes(0.4, 0.0);
        Rebuild(svc);

        var hold = svc.HoldFullClapLevel();
        Rebuild(svc);
        Assert.Equal((0.4f, 1f), Levels(svc));

        hold.Dispose();
        Assert.Equal((0.4f, 0f), Levels(svc));
    }
}
