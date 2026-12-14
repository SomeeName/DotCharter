using DotCharter.UI;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.UI;

/// <summary>
///     Regression tests for UI audit 2026-07-25 finding 3.1: the DI container
///     was never disposed. <c>App._serviceProvider</c> was assigned in
///     <c>OnFrameworkInitializationCompleted</c> and read nowhere, so on the
///     CLEAN shutdown path (out-of-process VST — the one path where managed
///     teardown is safe, and the stated exit criterion for deleting the
///     <c>TerminateNow</c> hack) the process left through the normal CRT path
///     with only <c>IAudioPlaybackService</c> disposed. The SQLite psarc index,
///     the LAN sockets, the stem separators' GPU handles and a
///     fully-implemented <c>StatusBarViewModel.Dispose()</c> never ran.
///
///     <c>ShutdownServices</c> itself is only reachable from a real app exit
///     under <c>AppConfig.OutOfProcessVst</c>, which no headless test can drive
///     — so the teardown SEQUENCE is extracted into
///     <c>AppShutdown.RunCleanShutdown</c> and pinned here instead. These would catch
///     the container dispose being dropped again, and the ordering constraint
///     that makes it correct.
/// </summary>
public sealed class CleanShutdownSequenceTests
{
    private sealed class RecordingDisposable(List<string> log, string name, bool throws = false)
        : IDisposable
    {
        public void Dispose()
        {
            log.Add(name);
            if (throws) throw new InvalidOperationException(name + " blew up");
        }
    }

    private static Action Flush(List<string> log, bool throws = false) => () =>
    {
        log.Add("flush");
        if (throws) throw new InvalidOperationException("flush blew up");
    };

    private static Action FlushConfig(List<string> log, bool throws = false) => () =>
    {
        log.Add("config");
        if (throws) throw new InvalidOperationException("config flush blew up");
    };

    /// <summary>The whole point of the fix: the container IS disposed.</summary>
    [Fact]
    public void CleanShutdown_DisposesTheContainer()
    {
        var log = new List<string>();

        AppShutdown.RunCleanShutdown(null, null, null, null, new RecordingDisposable(log, "container"));

        Assert.Contains("container", log);
    }

    /// <summary>Config flush first (config saves are COALESCED — a
    /// SaveAppConfig only arms a debounced background write, so what the user
    /// changed in the last quarter second is still only in memory — and it runs
    /// ahead of the step most likely to be slow or to throw), audio second (its
    /// ordering against IDspChainService is load-bearing and must not depend on
    /// registration order), log flush third (so the log survives a service
    /// throwing on the way out), container last (AppLogger is one of its
    /// singletons and its Dispose drains the teardown's own log lines — and
    /// resolving anything from a disposed provider would throw
    /// ObjectDisposedException).</summary>
    [Fact]
    public void CleanShutdown_RunsConfigThenAudioThenFlushThenContainer()
    {
        var log = new List<string>();

        AppShutdown.RunCleanShutdown(
            null,
            FlushConfig(log),
            new RecordingDisposable(log, "audio"),
            Flush(log),
            new RecordingDisposable(log, "container"));

        Assert.Equal(new[] { "config", "audio", "flush", "container" }, log);
    }

    /// <summary>The clean path is one of the two places a coalesced config write
    /// can still reach the disk (the other is <c>AppShutdown.TerminateNow</c>, which
    /// TerminateProcess-es). Without this step every setting changed inside the
    /// debounce window is lost on a normal quit — and nothing else would notice,
    /// because the in-memory config was right the whole time.</summary>
    [Fact]
    public void CleanShutdown_FlushesTheCoalescedConfigWriter()
    {
        var log = new List<string>();

        AppShutdown.RunCleanShutdown(null, FlushConfig(log), null, null, null);

        Assert.Contains("config", log);
    }

    /// <summary>One service throwing must not cost the others their teardown —
    /// an exception from the audio engine used to be the last thing that ran.</summary>
    [Fact]
    public void CleanShutdown_StillDisposesTheContainer_WhenEarlierStepsThrow()
    {
        var log = new List<string>();

        AppShutdown.RunCleanShutdown(
            null,
            FlushConfig(log, throws: true),
            new RecordingDisposable(log, "audio", throws: true),
            Flush(log, throws: true),
            new RecordingDisposable(log, "container"));

        Assert.Equal(new[] { "config", "audio", "flush", "container" }, log);
    }

    /// <summary>And a throwing container must not escape into Avalonia's Exit
    /// handler, where it would surface as a crash on quit.</summary>
    [Fact]
    public void CleanShutdown_SwallowsAThrowingContainer()
    {
        var log = new List<string>();

        AppShutdown.RunCleanShutdown(null, null, null, null, new RecordingDisposable(log, "container", throws: true));

        Assert.Contains("container", log);
    }

    /// <summary>A closing DotCharter that still held the AI apps pipe made every new window
    /// report "another DotCharter already serves them" and hung AI apps. The pipe goes first,
    /// before any step that can stall.</summary>
    [Fact]
    public void CleanShutdown_ReleasesTheAiAppsPipeBeforeAnythingElse()
    {
        var log = new List<string>();

        AppShutdown.RunCleanShutdown(
            () => log.Add("ai-apps"),
            FlushConfig(log),
            new RecordingDisposable(log, "audio"),
            Flush(log),
            new RecordingDisposable(log, "container"));

        Assert.Equal(new[] { "ai-apps", "config", "audio", "flush", "container" }, log);
    }

    private sealed class FakeAiApps(bool running) : DotCharter.Services.Online.AiApps.IAiAppServer
    {
        public int Stops { get; private set; }
        public bool IsRunning => running;
        public IReadOnlyList<DotCharter.Services.Online.AiApps.AiAppClient> Clients => [];
        public string BridgePath => string.Empty;
        public event EventHandler? ClientsChanged { add { } remove { } }
        public DotCharter.Services.Online.AiApps.AiAppServerStart Start() => DotCharter.Services.Online.AiApps.AiAppServerStart.Started;
        public Task StopAsync()
        {
            Stops++;
            return Task.CompletedTask;
        }
        public int Releases { get; private set; }
        public Task ReleaseAsync()
        {
            Releases++;
            return Task.CompletedTask;
        }
        public Task DisconnectAllAsync() => Task.CompletedTask;
    }

    /// <summary>The shutdown's first step releases an open pipe and leaves a closed one alone.</summary>
    [Fact]
    public void ReleaseForShutdown_ClosesAnOpenPipeOnly()
    {
        var open = new FakeAiApps(running: true);
        var closed = new FakeAiApps(running: false);

        DotCharter.Services.Online.AiApps.AiAppServerSetting.ReleaseForShutdown(open, TimeSpan.FromSeconds(60));
        DotCharter.Services.Online.AiApps.AiAppServerSetting.ReleaseForShutdown(closed, TimeSpan.FromSeconds(60));

        // Released, not stopped: the bridges are not told goodbye, so they reconnect to the next DotCharter (#1413).
        Assert.Equal(1, open.Releases);
        Assert.Equal(0, open.Stops);
        Assert.Equal(0, closed.Releases);
    }

    private sealed class WedgedAudio(List<string> log)
        : IDisposable, DotCharter.Tone.Audio.Abstractions.INativeTeardownOutcome
    {
        public bool TeardownLeftNativeCallRunning { get; private set; }

        public void Dispose()
        {
            log.Add("audio");
            TeardownLeftNativeCallRunning = true;
        }
    }

    /// <summary>The audio teardown once gave up on a device reopen stuck in the driver; the
    /// container disposal after it never returned and the closed app ran on, growing to 80 GB.
    /// When the audio reports a native call left running, the log is still flushed, the
    /// container is skipped and the caller is told to end the process hard.</summary>
    [Fact]
    public void CleanShutdown_SkipsTheContainer_WhenTheAudioLeftANativeCallRunning()
    {
        var log = new List<string>();

        var end = AppShutdown.RunCleanShutdown(
            null, null, new WedgedAudio(log), Flush(log), new RecordingDisposable(log, "container"));

        Assert.Equal(AppShutdown.CleanShutdownEnd.NativeCallLeftRunning, end);
        Assert.Equal(new[] { "audio", "flush" }, log);
    }

    /// <summary>Each step is logged with its time, so the next hang names its step.</summary>
    [Fact]
    public void CleanShutdown_LogsEveryStepItRuns()
    {
        var lines = new List<string>();
        var steps = new DotCharter.UI.Diagnostics.ShutdownStepLog(() => 0, lines.Add);

        var end = AppShutdown.RunCleanShutdown(null, null, null, null, null, steps);

        Assert.Equal(AppShutdown.CleanShutdownEnd.Finished, end);
        Assert.Equal(4, lines.Count);
        Assert.StartsWith("Shutdown step 'release AI apps'", lines[0], StringComparison.Ordinal);
        Assert.EndsWith("dispose container 0 ms", steps.Summary(), StringComparison.Ordinal);
    }

    [Fact]
    public void CleanShutdown_ToleratesEverythingBeingNull() => AppShutdown.RunCleanShutdown(null, null, null, null, null);

    // ---- the truncated-chain class of fault ------------------------------------
    //
    // The tests above prove RunCleanShutdown REACHES the container. They said
    // nothing about what the container then does, and that is where the real
    // 2026-08-29 defect lived: the container's own disposal chain stopped part
    // way through and the guard above turned that into silence.

    private sealed class AsyncOnlyDisposable : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    // Two distinct types so the CREATION order (which is what the container
    // walks backwards, not the registration order) is set by this test, not by
    // how GetServices happens to enumerate.
    private sealed class CreatedFirst(List<string> log) : IDisposable
    {
        public void Dispose() => log.Add("created-first");
    }

    private sealed class CreatedLast(List<string> log) : IDisposable
    {
        public void Dispose() => log.Add("created-last");
    }

    /// <summary>
    ///     The framework behaviour the composition-root lint
    ///     (<c>AppServiceGraphTests.No_registered_type_is_async_disposable_only</c>)
    ///     exists for, pinned here so it is a stated contract rather than
    ///     folklore: <c>ServiceProvider.Dispose()</c> disposes singletons in
    ///     REVERSE creation order and THROWS when it reaches one that implements
    ///     <see cref="IAsyncDisposable" /> without <see cref="IDisposable" /> —
    ///     leaving every singleton created BEFORE it undisposed.
    ///     <c>MultiplayerViewModel</c> was that singleton, created early, so the
    ///     chain was cut near its start.
    /// </summary>
    [Fact]
    public void AnAsyncOnlyDisposableSingleton_TruncatesTheContainerDisposalChain()
    {
        var log = new List<string>();
        var services = new ServiceCollection();
        // Registered by TYPE, not as instances: the container only tracks what
        // it CONSTRUCTED, and an externally-created instance handed to
        // AddSingleton(instance) is left alone (measured — it does not throw).
        services.AddSingleton(log);
        services.AddSingleton<CreatedFirst>();
        services.AddSingleton<AsyncOnlyDisposable>();
        services.AddSingleton<CreatedLast>();

        var provider = services.BuildServiceProvider();
        // RESOLUTION is what puts an instance on the container's disposal list,
        // so these three lines — not the registration order — fix the order the
        // container will walk BACKWARDS.
        provider.GetRequiredService<CreatedFirst>();
        provider.GetRequiredService<AsyncOnlyDisposable>();
        provider.GetRequiredService<CreatedLast>();

        Assert.Throws<InvalidOperationException>(() => provider.Dispose());

        // The reverse walk reaches "created-last", then the async-only one and
        // throws. Everything created BEFORE the offender — here, one singleton;
        // in the real app, most of them — never gets disposed at all.
        Assert.Contains("created-last", log);
        Assert.DoesNotContain("created-first", log);
    }

    /// <summary>
    ///     And the shutdown must not make that invisible. Since the container
    ///     step is guarded, a throw from inside it is swallowed — so the ONLY
    ///     protection is that no registration has the shape above. This asserts
    ///     the negative directly on the real composition root's container:
    ///     resolve a singleton, dispose the provider, and require that the
    ///     dispose does not throw at all.
    /// </summary>
    [Fact]
    public void TheRealContainer_DisposesWithoutThrowing()
    {
        var services = new ServiceCollection();
        App.ConfigureServices(services, new JsonConfigurationService());
        var provider = services.BuildServiceProvider();

        // Put a disposable singleton on the disposal list exactly as a real
        // session would. (The original offender, the LAN multiplayer view
        // model, was removed with LAN multiplayer on 2026-09-19.)
        _ = provider.GetService<IConfigurationService>();

        var thrown = Record.Exception(() => provider.Dispose());

        Assert.True(thrown is null,
            $"ServiceProvider.Dispose() threw — the disposal chain is TRUNCATED at whatever it " +
            $"reached, and every singleton created earlier leaks: {thrown}");
    }
}
