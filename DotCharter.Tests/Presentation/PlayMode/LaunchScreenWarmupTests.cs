using DotCharter.Presentation.Screens.PlayMode;
using DotCharter.UI.ViewModels.PlayMode;

namespace DotCharter.Tests.Presentation.PlayMode;

/// <summary>The launch screen's deferred first refresh and its figures,
/// without a play-mode view model.</summary>
public sealed class LaunchScreenWarmupTests
{
    private readonly List<string> _log = [];
    private readonly List<Action> _posted = [];

    private LaunchScreenWarmup Create(Func<Task>? ensureLibrary = null) =>
        new(ensureLibrary ?? (() =>
            {
                _log.Add("scan");
                return Task.CompletedTask;
            }),
            () => _log.Add("refresh"), _posted.Add, new FakeAppLogger());

    [Fact]
    public void FirstEntry_OnlyPosts_TheScanRunsInThePostedPass()
    {
        var warmup = Create();

        warmup.Enter();

        // Nothing runs on the first frame: the boot surface paints first.
        Assert.Empty(_log);
        Assert.Single(_posted);
        _posted[0]();
        Assert.Equal(["refresh", "scan", "refresh"], _log);
        Assert.True(warmup.ScanCompleted);
    }

    [Fact]
    public void LaterEntries_RefreshWithoutAnotherScan()
    {
        var warmup = Create();
        warmup.Enter();
        _posted[0]();
        _log.Clear();

        warmup.Enter();

        Assert.Equal(["refresh"], _log);
        Assert.Single(_posted);
    }

    [Fact]
    public async Task AFailedScan_StillCountsAsFinished()
    {
        var warmup = Create(() => throw new IOException("library folder gone"));

        await warmup.WarmAsync();

        Assert.True(warmup.ScanCompleted);
        Assert.Equal(["refresh", "refresh"], _log);
    }

    [Fact]
    public void Compose_PrintsRealFiguresAndUnknownStates()
    {
        var loc = FakeLocalization.KeysOnly();

        var ready = LaunchFacts.Compose(loc, songCount: 12, librarySongCount: 10, scanning: false, scanCompleted: true,
            inputSampleRate: 48000, latencyMs: 9.5, appVersion: "1.6.0");
        Assert.Equal(LaunchLibraryState.Ready, ready.LibraryState);
        Assert.Equal("PlayMode_Launch_LibraryReady", ready.LibraryStateLabel);
        Assert.True(ready.IsInputConnected);
        Assert.True(ready.HasLatency);
        Assert.Equal("1.6.0", ready.AppVersion);

        var fresh = LaunchFacts.Compose(loc, 0, 0, scanning: false, scanCompleted: false, inputSampleRate: 0, latencyMs: 0,
            appVersion: "");
        Assert.Equal(LaunchLibraryState.NotScanned, fresh.LibraryState);
        Assert.Equal("PlayMode_Launch_LibraryPending", fresh.LibraryStateLabel);
        Assert.Equal(LaunchInputState.NoInput, fresh.InputState);
        Assert.Equal("PlayMode_Launch_InputNone", fresh.InputLabel);
        Assert.False(fresh.HasLatency);
    }
}
