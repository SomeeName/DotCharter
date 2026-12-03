using System.Reflection;
using DotCharter.Tone.Audio;
using DotCharter.Tone.Audio.Engine;
using JuceSharp;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     The limiter a user sets in Settings ▸ Audio reaches the running engine at
///     once and survives an engine rebuild (a device change, the NAM 48 kHz
///     request, a watchdog recovery). A real engine on the Null device reports
///     what the service pushed. The behaviour side of
///     <c>MasterLimiterOptInTests.TheEngineRebuild_ReplaysTheLimiter</c>.
/// </summary>
[Collection("NativeEngine")]
public sealed class MasterLimiterRebuildNullDeviceTests : IDisposable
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

    private static (bool Enabled, float CeilingDb) Limiter(JuceAudioPlaybackService svc)
    {
        var engine = svc.EngineForTesting ?? throw new InvalidOperationException("no engine after the rebuild");
        var (enabled, ceiling, _) = engine.GetMasterLimiter();
        // The engine stores the ceiling as a gain, so it reads back a few millionths off.
        return (enabled, MathF.Round(ceiling, 2));
    }

    [Fact]
    public void ALimiterSetFromSettings_ReachesTheRunningEngine_AndEachRebuiltOne()
    {
        using var svc = new JuceAudioPlaybackService(FakeLocalization.English());
        Rebuild(svc);
        Assert.Equal((true, -0.3f), Limiter(svc));

        svc.SetMasterLimiter(MasterLimiterSetting.Create(true, -3f));
        Assert.Equal((true, -3f), Limiter(svc));

        Rebuild(svc);
        Assert.Equal((true, -3f), Limiter(svc));

        svc.SetMasterLimiter(MasterLimiterSetting.Create(false, -6f));
        Rebuild(svc);
        Assert.False(Limiter(svc).Enabled);
    }
}
