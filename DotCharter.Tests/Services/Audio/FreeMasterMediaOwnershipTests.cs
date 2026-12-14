using System.Reflection;
using DotCharter.Tone.Audio;
using DotCharter.Tone.Audio.Engine;

namespace DotCharter.Tests.Services.Audio;

public sealed class FreeMasterMediaOwnershipTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [Fact]
    public void MasterReset_SettlesTheCanonicalLoadedIdentityAtTheCurrentRequestGeneration()
    {
        using var service = LoadedService();

        service.FreeMasterAudio();

        AssertSettled(service, 8);
    }

    [Fact]
    public async Task CancelledTemporaryLoadAfterMasterReset_CannotResurrectThePreviousLoadedIdentity()
    {
        using var service = LoadedService();
        service.FreeMasterAudio();
        var request = service.Media.RequestMediaLoad("take.wav", true, out var previous);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MediaSourceSwap.Queue(
            () => throw new InvalidOperationException("A cancelled decode must not start."), cancellation.Token,
            Field<object>(service, "_gate"),
            service.Media.DecideMedia,
            request, previous));

        AssertSettled(service, 8);
        Assert.Null(service.Media.OwnershipState.TemporaryOwner);
    }

    private static JuceAudioPlaybackService LoadedService()
    {
        // Constructor leaves the native engine absent; only logical ownership is seeded.
        var service = new JuceAudioPlaybackService(FakeLocalization.KeysOnly());
        var request = new MediaLoadRequest("song.wav", 7);
        service.Media.SeedLoadedForTesting(request);
        return service;
    }

    private static void AssertSettled(JuceAudioPlaybackService service, long generation)
    {
        var state = service.Media.OwnershipState;
        Assert.Null(state.Requested.Identity);
        Assert.Equal(generation, state.Requested.Generation);
        Assert.Equal(state.Requested, state.Loaded);
        Assert.Equal(state.Loaded, service.Media.LoadedLoad);
        Assert.Equal(generation, service.CurrentMediaGeneration);
        Assert.Equal("", service.CurrentAudioPath);
    }

    private static T Field<T>(JuceAudioPlaybackService service, string name) =>
        Assert.IsType<T>(typeof(JuceAudioPlaybackService).GetField(name, PrivateInstance)!.GetValue(service));
}
