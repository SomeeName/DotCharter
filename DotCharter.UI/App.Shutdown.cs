// The exit path, a static class beside App (not an App partial): the IsExiting flag, the hard TerminateNow shutdown, the clean
// out-of-process-VST shutdown and its pinned teardown order, and the two kernel32
// imports they terminate the process with.

using DotCharter.Services.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using DotCharter.Services.Infrastructure.Recovery;

namespace DotCharter.UI;

internal static class AppShutdown
{
    // Set as the very first thing on the X-close / Exit path. Used by
    // MainWindow and other shutdown sites to short-circuit destructive
    // teardown (VST plugin unload in particular is a frequent crash source
    // — AGPF / BIAS / Helix all access-violate during their unload path
    // on some Windows builds). With this flag set we drain queued saves,
    // flush logs and TerminateProcess; the OS reclaims memory and handles.
    public static bool IsExiting;

    /// <summary>
    /// Final shutdown: persist config, flush the log, then
    /// <c>TerminateProcess</c> so we never enter the CRT exit /
    /// DLL-detach path (which on Windows fast-fails inside ucrtbase or
    /// inside a misbehaving VST3 plugin's static destructors).
    /// Idempotent and safe to call from multiple shutdown sites
    /// (MainWindow.OnClosing, desktop.Exit, …).
    /// </summary>
    public static void TerminateNow()
    {
        if (Interlocked.Exchange(ref _terminateOnce, 1) != 0) return;
        IsExiting = true;
        // The close guard already saved or explicitly discarded the open work.
        // Dispose never runs here, so clear recovery evidence before flushing logs.
        try { (App.Services?.GetService<ICrashRecoveryService>())?.NotifyCleanShutdown(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[Shutdown] Recovery clear failed: {ex.Message}"); }
        // A click level saves once its slider rests; hand a waiting one to the
        // config now, before the config flush below writes it out.
        SaveWaitingClickLevels(Transport, App.Services?.GetService<IAppLogger>());
        // Config saves are COALESCED (JsonConfigurationService arms a debounced
        // background write instead of paying fsync on the UI thread), and this
        // path TerminateProcess-es — so without this line every setting changed
        // inside the last debounce window dies with the process. Same reason as
        // the usage flush below: Dispose never runs here.
        try { (App.Services?.GetService<IConfigurationService>())?.Flush(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[Shutdown] Config flush failed: {ex.Message}"); }
        // The chart synth's instrument picks save on their own queue; a pick
        // made just before closing would die with the process.
        FlushChartSynthInstruments(ChartSynthInstruments, App.Services?.GetService<IAppLogger>());
        // Dispose never runs on this path. Drain the save queue while leaving
        // in-process VST instances alone.
        try { (App.Services?.GetService<DotCharter.Services.Session.IProjectSessionService>())?.DrainSaveCompanions(); }
        catch (Exception ex) { App.Services?.GetService<IAppLogger>()?.Warning(AppLogCategory.Project, "Shutdown: save companions could not be drained.", ex); }
        try { (App.Services?.GetService<IAppLogger>())?.Flush(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[Shutdown] Flush failed: {ex.Message}"); }
        // This path TERMINATES the process, so it is the only place the session's
        // usage counts can still reach disk — Dispose never runs.
        try { (App.Services?.GetService<IUsageTracker>())?.Flush(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[Shutdown] Usage flush failed: {ex.Message}"); }
        try { TerminateProcess(GetCurrentProcess(), 0); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[Shutdown] TerminateProcess failed: {ex.Message}"); }
        // If TerminateProcess somehow fails (e.g. when we run inside the
        // test harness with elevated security), fall back to Environment.Exit.
        try { Environment.Exit(0); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[Shutdown] Environment.Exit failed: {ex.Message}"); }
    }

    private static int _terminateOnce;

    /// <summary>The chart synth's instrument coordinator once it has STARTED: the
    /// exit paths flush its queued saves and never construct it just to
    /// flush, so this is null when it never ran.</summary>
    internal static DotCharter.Services.Audio.ChartSynth.ChartSynthInstrumentCoordinator? ChartSynthInstruments { get; set; }

    /// <summary>How long an exit path waits for queued instrument saves: a bound,
    /// because a stuck disk must not hold the closing window open.</summary>
    private static readonly TimeSpan ShutdownSaveFlushCap = TimeSpan.FromSeconds(3);

    /// <summary>Flushes the instrument picks' save queue with <see cref="ShutdownSaveFlushCap" />,
    /// and SAYS so in the log when it times out or throws (a pick may be lost); both
    /// exit paths flush the logger after this.</summary>
    private static void FlushChartSynthInstruments(
        DotCharter.Services.Audio.ChartSynth.ChartSynthInstrumentCoordinator? instruments, IAppLogger? logger)
    {
        if (instruments == null) return;
        try
        {
            if (!instruments.Flush(ShutdownSaveFlushCap))
            {
                logger?.Warning(AppLogCategory.Audio,
                    $"Shutdown: chart synth instrument saves did not finish within {ShutdownSaveFlushCap.TotalSeconds:0} s; the last pick may be lost.");
            }
        }
        catch (Exception ex)
        {
            logger?.Warning(AppLogCategory.Audio, "Shutdown: flushing the chart synth instrument saves failed.", ex);
        }
    }
    /// <summary>The transport view model once startup has built it, so the exit
    /// paths can save a click level still waiting on its slider.</summary>
    internal static ViewModels.Editor.TransportViewModel? Transport { get; set; }

    /// <summary>Disposes the transport's click levels, which saves a waiting level to
    /// the config; the caller flushes the config right after. The container is never
    /// disposed on the hard exit, so this cannot wait for it.</summary>
    private static void SaveWaitingClickLevels(ViewModels.Editor.TransportViewModel? transport, IAppLogger? logger)
    {
        try { transport?.ClickVolumes.Dispose(); }
        catch (Exception ex) { logger?.Warning(AppLogCategory.Audio, "Shutdown: saving the click levels failed.", ex); }
    }

    private static int _cleanShutdown;

    /// <summary>
    /// Decide the shutdown strategy at window-close time. Returns true when
    /// the clean path is safe: the audio service guarantees no third-party
    /// VST code runs in-process (0.12.0 out-of-process hosting), so ordinary
    /// teardown cannot hit the plugin access-violation class TerminateNow
    /// exists to dodge. The caller then lets the normal Avalonia close
    /// proceed and <see cref="ShutdownServices"/> disposes the audio stack.
    /// </summary>
    public static bool TryBeginCleanShutdown()
    {
        try
        {
            var audio = App.Services?.GetService<IAudioPlaybackService>();
            if (audio is not { SupportsCleanShutdown: true }) return false;
            Interlocked.Exchange(ref _cleanShutdown, 1);
            IsExiting = true;
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Shutdown] Clean-shutdown probe failed: {ex.Message}");
            return false;
        }
    }

    internal static void ShutdownServices(IDisposable? container)
    {
        if (Interlocked.CompareExchange(ref _cleanShutdown, 0, 0) == 1)
        {
            // Clean path (out-of-process VST active): dispose the audio
            // service — which quits the sandbox child, disarms the bridge
            // and destroys the JUCE engine with zero third-party plugin
            // code in-process — then flush and exit through the normal CRT
            // path. Proving this path stays crash-free is the exit
            // criterion for deleting the TerminateNow hack entirely.
            if (Interlocked.Exchange(ref _terminateOnce, 1) != 0) return;
            IsExiting = true;
            // Resolve everything BEFORE the container goes away — GetService on
            // a disposed ServiceProvider throws ObjectDisposedException.
            var logger = App.Services?.GetService<IAppLogger>();
            var config = App.Services?.GetService<IConfigurationService>();
            var aiApps = App.Services?.GetService<DotCharter.Services.Online.AiApps.IAiAppServer>();
            var instruments = ChartSynthInstruments;
            var transport = Transport;
            var steps = new Diagnostics.ShutdownStepLog(
                () => Environment.TickCount64, line => logger?.Info(AppLogCategory.Application, line));
            var watchdog = Platform.ExitWatchdogHost.Start(logger, steps);
            var end = RunCleanShutdown(
                () => DotCharter.Services.Online.AiApps.AiAppServerSetting.ReleaseForShutdown(aiApps, TimeSpan.FromSeconds(2)),
                () =>
                {
                    SaveWaitingClickLevels(transport, logger);
                    config?.Flush();
                    FlushChartSynthInstruments(instruments, logger);
                },
                App.Services?.GetService<IAudioPlaybackService>(),
                () => logger?.Flush(),
                container,
                steps);
            watchdog.MarkShutdownFinished(Environment.TickCount64);
            // A native call is stuck in the driver and the rest of the exit can
            // wait on it for good: leave the way the legacy path does.
            if (end != CleanShutdownEnd.NativeCallLeftRunning) return;
            Interlocked.Exchange(ref _terminateOnce, 0);
            TerminateNow();
            return;
        }

        // Legacy path: in-proc plugins may be live. Avalonia fires
        // desktop.Exit after the main window finishes closing; by now
        // MainWindow.OnClosing has already requested termination — this is
        // just a defence in depth.
        TerminateNow();
    }

    /// <summary>How <see cref="RunCleanShutdown" /> ended.</summary>
    internal enum CleanShutdownEnd
    {
        /// <summary>Every step ran, the container included.</summary>
        Finished,

        /// <summary>The audio teardown gave up on a native call still running in the driver, so
        /// the container was left alone and the caller must end the process hard.</summary>
        NativeCallLeftRunning,
    }

    /// <summary>
    /// The clean-shutdown teardown sequence, in the one order that is correct.
    /// Extracted from <see cref="ShutdownServices" /> so the ORDER can be
    /// pinned by a test (<c>CleanShutdownSequenceTests</c>) — the branch itself
    /// only runs on a real app exit under out-of-process VST, which no headless
    /// test can drive.
    ///
    /// **This sequence is for the clean path ONLY.** The legacy path
    /// <c>TerminateProcess</c>es while in-proc VST3 plugins are still loaded,
    /// and running managed teardown there is precisely the access-violation
    /// class <see cref="TerminateNow" /> exists to dodge
    /// (<c>MainWindow.OnClosing</c> calls it deliberately).
    ///
    /// Why this order:
    /// 0. **AI apps pipe first.** A closing DotCharter that still holds the
    ///    pipe makes every new window report that another DotCharter serves AI
    ///    apps, and AI apps hang on it. Nothing later in this list may keep it.
    /// 1. **Config flush.** Config saves are COALESCED — a
    ///    <c>SaveAppConfig</c> only arms a debounced background write — so
    ///    anything the user changed in the last quarter second is still in
    ///    memory. It runs ahead of the audio teardown because that is the step
    ///    most likely to be slow or to throw.
    /// 2. **Audio.** Disposing it quits the sandbox child, disarms the
    ///    bridge and destroys the JUCE engine. Its ordering against
    ///    <c>IDspChainService</c> is load-bearing and should not depend on
    ///    where the two happen to sit in <c>ConfigureServices</c>. When it
    ///    reports a native call still stuck in the driver
    ///    (<see cref="DotCharter.Tone.Audio.Abstractions.INativeTeardownOutcome" />),
    ///    the container is skipped: its later disposals can wait on that call for
    ///    good, which once left a closed DotCharter running for good.
    /// 3. **Log flush.** Everything logged up to here reaches disk even if
    ///    a service throws on the way out.
    /// 4. **Container last.** <c>AppLogger</c> is one of its singletons and its
    ///    <c>Dispose</c> drains whatever the teardown itself logs.
    ///
    /// Every step is independently guarded and timed (<see cref="Diagnostics.ShutdownStepLog" />):
    /// one service throwing must not cost the others their teardown.
    /// </summary>
    internal static CleanShutdownEnd RunCleanShutdown(
        Action? releaseAiApps, Action? flushConfig, IDisposable? audio, Action? flushLog, IDisposable? container,
        Diagnostics.ShutdownStepLog? steps = null)
    {
        steps ??= new Diagnostics.ShutdownStepLog(() => Environment.TickCount64, null);
        steps.Run("release AI apps", () => releaseAiApps?.Invoke());
        steps.Run("flush config", () => flushConfig?.Invoke());
        steps.Run("dispose audio", () => audio?.Dispose());
        var nativeLeftRunning = audio is DotCharter.Tone.Audio.Abstractions.INativeTeardownOutcome
        {
            TeardownLeftNativeCallRunning: true
        };
        steps.Run("flush log", () => flushLog?.Invoke());
        if (nativeLeftRunning) return CleanShutdownEnd.NativeCallLeftRunning;

        // The container disposes the logger, so this step's line cannot be written after it;
        // the exit watchdog still sees it as the running step if it never returns.
        steps.Begin("dispose container");
        try { container?.Dispose(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[Shutdown] Container dispose failed: {ex.Message}"); }
        steps.Finish();
        return CleanShutdownEnd.Finished;
    }

    /// <summary>
    /// The release itself, static so the default gate can drive it without an
    /// Avalonia application (<c>UI/IsolatedAppTeardownTests</c>); <see cref="App.ReleaseForIsolatedTeardown" /> calls it: undo the hooks
    /// newest first, then dispose the container — which disposes the logger and
    /// so stops its pump threads and flush timer.
    /// </summary>
    internal static void ReleaseProcessWideState(List<Action> unhooks, IDisposable? container)
    {
        for (var i = unhooks.Count - 1; i >= 0; i--) unhooks[i]();
        unhooks.Clear();
        container?.Dispose();
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();
}
