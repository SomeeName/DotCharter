// The startup sequence App runs: the config prewarm, the container build, service wiring, the main window and the phase timing lines.
using DotCharter.Tone.Diagnostics;
using DotCharter.UI.Theming;
using Avalonia.Controls.ApplicationLifetimes;
using DotCharter.UI.Input;
using DotCharter.UI.Views;
using Microsoft.Extensions.DependencyInjection;
using MainWindowViewModel = DotCharter.UI.ViewModels.Shell.MainWindowViewModel;
using ProjectState = DotCharter.Services.State.ProjectState;
using TransportViewModel = DotCharter.UI.ViewModels.Editor.TransportViewModel;

namespace DotCharter.UI;

/// <summary>
///     One boot of the app, in the order it has to happen. <see cref="App" /> builds one per
///     <c>OnFrameworkInitializationCompleted</c>: <see cref="BuildContainer" /> first, then
///     <see cref="Run" /> once App has published the new container. Startup order
///     and timing rules: docs/agents/ui/rendering-perf-detail.md.
/// </summary>
/// <param name="configService">The configuration service App created, whose first load <see cref="Prewarm" /> started.</param>
/// <param name="processWideUnhooks">Where every process-wide hook is recorded so App can undo it.</param>
/// <param name="currentServices">
///     The container App currently publishes (null after an isolated teardown); read late by the work that runs
///     after startup returns.
/// </param>
internal sealed class AppStartupSequence(
    JsonConfigurationService configService, List<Action> processWideUnhooks, Func<IServiceProvider?> currentServices)
{
    private System.Diagnostics.Stopwatch _boot = new();
    private long _diBuiltMs;

    /// <summary>The worker-thread warmup <see cref="App.Initialize" /> starts while App.axaml is parsed.</summary>
    internal static void Prewarm(JsonConfigurationService configService) =>
        // Warm appconfig.json / keybinds.json on a worker thread while the UI
        // thread parses App.axaml (~300 ms). The first LoadAppConfig call costs
        // ~90 ms (file read + System.Text.Json metadata build) and would
        // land on the UI thread in the middle of service wiring; by the time
        // wiring asks for the config it is a cached-reference read. Errors are
        // buffered by the service and replayed once the logger is attached.
        _ = Task.Run(() =>
        {
            configService.LoadAppConfig();
            configService.LoadKeybinds();
            // Same trick for the RS gear catalogue: a Lazy over a 144 KB
            // embedded JSON blob (613 gear entries + their knobs), measured
            // 64.9 ms on first touch. ToneDesignerDialogViewModel must not force
            // it from a FIELD INITIALIZER, i.e. inside the composition root's
            // view-model graph phase, before the window exists; it is deferred
            // to the dialog's first layout, and this warms it in parallel so
            // even that read is a cached-reference read. Thread-safe by
            // construction (Lazy with the default publication mode) and
            // throw-free (its factory returns the Empty catalogue on failure).
            _ = DotCharter.Tone.Audio.Dsp.Tones.RsGearCatalog.Shared;
        });

    /// <summary>Holds GC off, starts the boot clock and the engine prefetch, and builds the container.</summary>
    internal ServiceProvider BuildContainer()
    {
        // Hold GC off the boot path — DI, the view-model graph, the compiled
        // shell markup, first layout — until the window is interactive. Sampled
        // on the R2R release build: ~400 ms of the boot was the UI thread
        // suspended for collections (Diagnostics/StartupGcHold). Ended in the
        // Opened → Background post below; never throws, reports on the
        // StartupPhases line.
        Diagnostics.StartupGcHold.Begin();
        // End-to-end boot timing (DI build → view-model graph → window
        // constructed). Logged once below so startup regressions are
        // measurable instead of anecdotal.
        _boot = System.Diagnostics.Stopwatch.StartNew();

        // Off the UI thread: the tone-rig catalogue + engine DLL load while the container builds.
        Tone.Audio.NativeEnginePrefetch.Start();
        var collection = new ServiceCollection();
        App.ConfigureServices(collection, configService, AppPlugins.PackageReaderFromEnvironment());
        return collection.BuildServiceProvider();
    }

    /// <summary>Everything after the container: settings, wiring, crash hooks, the shell and the main window.</summary>
    internal void Run(IServiceProvider services, object? lifetime, Action onDesktopExit)
    {
        // Nothing we spawn may outlive us. TerminateNow TerminateProcess-es this
        // process, so no managed cleanup ever runs — a job object is the only
        // mechanism that survives that, and children inherit it automatically, so
        // this single call also covers juce_vst_host.exe (spawned from C++) and
        // every ffmpeg/yt-dlp/demucs the app will ever start.
        global::DotCharter.Services.Infrastructure.Process.ChildProcessJob.EnsureCurrentProcessIsContained(
            services.GetService<IAppLogger>());
        // Process-wide statics reached from the services: before any catalogue is built.
        AppStatics.Wire(services);
        _diBuiltMs = _boot.ElapsedMilliseconds;

        var configService = services.GetRequiredService<IConfigurationService>();
        var appConfig = configService.LoadAppConfig();
        var localization = services.GetRequiredService<ILocalizationService>();
        AppCultureSetup.Apply(localization, appConfig.LanguageCulture, WritablePaths.ConfigRoot);

        StartAiAppsIfOn(appConfig);

        AppThemeSetup.Apply(services.GetRequiredService<IThemeService>(), appConfig, processWideUnhooks, currentServices);

        var projectState = services.GetRequiredService<ProjectState>();
        projectState.Keybinds = configService.LoadKeybinds();
        AppStartupSettings.Mirror(services, projectState, appConfig);
        WireEditing(services);

        var logger = services.GetRequiredService<IAppLogger>();
        logger.Info(AppLogCategory.Application, "DotCharter application services initialized.");
        // A refused plugin is a WARNING, which the status bar surfaces: resolve it first
        // so it is subscribed. The app runs on without the plugin.
        _ = services.GetRequiredService<IStatusBarService>();
        AppPlugins.ReportPlugins(services, logger, localization);
        AppPlugins.Activate(services);
        WireTimingSinks(services, logger);

        // Flush any buffered early-startup errors that were captured before the logger existed.
        if (configService is JsonConfigurationService jsonConfig) jsonConfig.Logger = logger;

        AppCrashHandlers.Create(configService, logger, currentServices).Install(processWideUnhooks);

        // Reinstall the smart console router (it filters native audio stdout).
        var consoleRouter = new ConsoleLogRouter(logger);
        consoleRouter.Install();
        processWideUnhooks.Add(consoleRouter.Uninstall);

        // AppKeybindRegistrar takes MainWindowViewModel as a constructor
        // argument, so RESOLVING THE REGISTRAR builds the entire view-model
        // graph. Stamping "services wired" after that and then resolving the
        // shell (by then a cached reference) would report vmGraph as ~0 ms and
        // hide the ~250 ms shell construction inside
        // "services". Resolve the shell explicitly first and stamp there; the
        // registrar gets the same singleton one line later, so construction
        // order is unchanged.
        var servicesReadyMs = _boot.ElapsedMilliseconds;
        var viewModel = services.GetRequiredService<MainWindowViewModel>();
        var viewModelMs = _boot.ElapsedMilliseconds;

        services.GetRequiredService<AppKeybindRegistrar>().RegisterAll();
        services.GetRequiredService<IKeybindRegistry>().RefreshBinds();
        // The MIDI controller's editor binds ride the same verbs; resolving
        // the dispatch is what starts it listening.
        var midiBindings = services.GetRequiredService<MidiBindingDispatch>();
        // Non-modal, fire-and-forget; the test host disables it by switch.
        services.GetRequiredService<DotCharter.Services.Update.UpdateCheckFlow>().StartStartupCheck();
        StartStartupChores();
        // One line when a test or measurement launch redirects the user folders.
        if (DotCharter.Tone.Infrastructure.Storage.UserDataFolders.DescribeOverride() is { } dataRoot)
            services.GetService<IAppLogger>()?.Info(AppLogCategory.Application, dataRoot);
        var keybindsMs = _boot.ElapsedMilliseconds;

        var times = new StartupPhaseTimes(_diBuiltMs, servicesReadyMs, viewModelMs, keybindsMs);
        if (lifetime is IClassicDesktopStyleApplicationLifetime desktop)
            ShowMainWindow(desktop, services, viewModel, midiBindings, appConfig, logger, times, onDesktopExit);
        else
            EndGcHoldWithoutDesktop();
    }

    private static void WireEditing(IServiceProvider services)
    {
        // Wire the editing scope so service-layer mutations follow the
        // currently focused track (set by clicking in any timeline panel).
        // When no track is focused the resolver returns null and the scope
        // falls back to ProjectState.ActiveArrangement / ActiveLevel.
        var registry = services.GetRequiredService<ITrackContextRegistry>();
        var scope = services.GetRequiredService<IEditingScope>();
        scope.SetResolver(() =>
        {
            var focused = registry.FocusedTrack;
            if (focused?.Level == null) return null;
            return new EditingTarget(focused.Arrangement, focused.Level);
        });

        // The keyboard target ladder's bottom rung. The pen already snaps the
        // playhead exactly the way the pointer does; the grid divisor it needs
        // lives on the transport view model, which the service layer must not
        // reach up to — hence the same installed-resolver idiom the editing
        // scope uses one block above.
        var editTargets = services.GetRequiredService<DotCharter.Services.Editing.Targets.IEditTargetService>();
        var penService = services.GetRequiredService<DotCharter.Services.Editing.Pen.IChartPenService>();
        var transportVm = AppShutdown.Transport = services.GetRequiredService<TransportViewModel>();
        editTargets.SetPenPositionProvider(() => penService.PenPosition(transportVm.GridDivisor));

        // Undo / redo refocuses the panel that owned the action so the user
        // sees the change happen on the same timeline they originally edited.
        var history = services.GetRequiredService<IHistoryService>();
        history.FocusRequested += target =>
        {
            if (target != null) registry.Focus(target);
        };
    }

    private static void WireTimingSinks(IServiceProvider services, IAppLogger logger)
    {
        // What a popover open costs on THIS box, per open: the owner reports a
        // ~200 ms freeze on Tempo / Mix / Tools / Tracks that no headless
        // measurement can see (the per-open popup HWND — see PopoverOpenTiming).
        Views.Shell.PopoverOpenTiming.Sink = (name, ms) =>
            logger.Info(AppLogCategory.Application,
                $"Popover '{name}' opened in {ms:F0} ms (Opening → Opened; popup host included).");

        // The same for an Inspector tab switch and a hosted dialog open.
        Diagnostics.SurfaceShowTiming.Sink = (name, ms) =>
            logger.Info(AppLogCategory.Application, $"Surface '{name}' shown in {ms:F0} ms (gesture → first idle tick).");
        Views.Shell.ArrangementSwitchTiming.Observe(services.GetRequiredService<ProjectState>());
        // What sent a strip's sideways scroll back toward its start, with the code that set it.
        Views.Editor.InspectorV3.StripScrollBackLog.Sink = line => logger.Info(AppLogCategory.Input, line);
        Diagnostics.SurfaceShowTiming.DetailSink = (name, ms) =>
        {
            if (ms >= 3) logger.Debug(AppLogCategory.Performance, $"Surface subscriber '{name}' took {ms:F1} ms.");
        };
    }

    private void ShowMainWindow(
        IClassicDesktopStyleApplicationLifetime desktop, IServiceProvider services, MainWindowViewModel viewModel,
        MidiBindingDispatch midiBindings, AppConfig appConfig, IAppLogger logger, StartupPhaseTimes times,
        Action onDesktopExit)
    {
        desktop.Exit += (_, _) => onDesktopExit();
        var window = new MainWindow();
        times = times with { WindowCtorMs = _boot.ElapsedMilliseconds };
        window.DataContext = viewModel;
        desktop.MainWindow = window;
        midiBindings.Dispatched += window.RequestChartFrame;

        StartCaptureInstallAndToneRestore(services, logger);

        // stem archives keyed on a library song's decoded WAV move to its WEM
        // key once, before a native re-decode of that WAV could orphan them. On the
        // pool; the headless host disables it by switch.
        _ = DotCharter.Services.Audio.StemSeparation.Cache.WemKeyAdoption.StartAtStartup(
            services.GetRequiredService<DotCharter.Services.Audio.StemSeparation.Cache.StemCacheStore>,
            () => services.GetRequiredService<DotCharter.Services.Library.Cache.LibraryAudioCacheStore>().Root,
            logger);

        times = times with { WindowConstructedMs = _boot.ElapsedMilliseconds };
        logger.Info(AppLogCategory.Application, times.StartupLine());

        // Machine-readable phase line, extended to "interactive": Opened
        // fires when the OS window is up; a Background-priority post from
        // there only runs once the render/layout/input queues have
        // drained — the closest proxy for time-to-interactive without
        // instrumenting the compositor. One line, key=value, stable
        // contract for the env-gated startup perf gate — extend, don't
        // reformat.
        //
        // r2r= is NOT decoration. PublishReadyToRun only applies to
        // `dotnet publish -r win-x64`, so bin/Release/net10.0/DotCharter.exe
        // JIT-compiles its entire startup path and reads roughly TWICE as
        // slow as the build we ship. Without this key every phase number
        // above is ambiguous, and a dev-build measurement gets diagnosed as
        // a product regression (see ReadyToRunProbe).
        window.Opened += (_, _) =>
        {
            RestoreRigMidiAfterFirstPaint(services, appConfig.RigMidiInputDevice, logger);

            var openedMs = _boot.ElapsedMilliseconds;
            Avalonia.Threading.Dispatcher.UIThread.Post(
                () =>
                {
                    Diagnostics.StartupGcHold.End();
                    logger.Info(AppLogCategory.Application, times.PhasesLine(openedMs, _boot.ElapsedMilliseconds));
                },
                Avalonia.Threading.DispatcherPriority.Background);
            StartProcessMemoryLog(logger);
            // Mirror the same phase numbers to the Session Health dashboard.
            Diagnostics.StartupDiagnostics.SetPhases(
                times.DiBuiltMs, times.ServicesReadyMs, times.ViewModelMs, times.KeybindsMs, times.WindowCtorMs,
                times.WindowConstructedMs, openedMs, _boot.ElapsedMilliseconds);
        };
    }

    // No desktop lifetime (headless boots, tests): nothing will post the
    // interactive end, so the hold ends here.
    private static void EndGcHoldWithoutDesktop() => Diagnostics.StartupGcHold.End();

    private static void StartCaptureInstallAndToneRestore(IServiceProvider services, IAppLogger logger) =>
        // Install the app's bundled freely-licensed NAM captures into the
        // local library so a fresh install has a starter capture set in the
        // pedalboard's "NAM Captures → Library" view without a TONE3000
        // sign-in. Idempotent + throw-free; off the UI thread (file copy +
        // hashing). No-op when the module/library is unavailable.
        _ = Task.Run(() =>
        {
            try
            {
                var library = services.GetService<DotCharter.Tone.Online.Tone3000.INamCaptureLibrary>();
                if (library is null) return;
                // Repair any captures a pre-fix download stored with a wrong
                // extension (.bin / wrong-case) — the neural loader dispatches
                // by lowercase extension, so those play silently otherwise.
                var repaired = library.MigrateFileExtensions();
                if (repaired > 0)
                {
                    logger.Info(AppLogCategory.Application,
                        $"Repaired {repaired} NAM capture file extension(s) in the library.");
                }

                var dir = Path.Combine(AppContext.BaseDirectory, "NamCaptures");
                DotCharter.Tone.Online.Tone3000.BundledNamCaptureInstaller.InstallFromDirectory(
                    library, dir, logger);
            }
            catch (Exception ex)
            {
                logger.Warning(AppLogCategory.Application, "Bundled NAM capture install failed.", ex);
            }

            // STRICTLY AFTER the install above, in the same task, and that
            // ordering is the whole point: a capture-backed preset names its
            // .nam by bare file name and resolves it against the capture
            // LIBRARY directory. On a fresh install those files only exist
            // there once InstallFromDirectory has copied them, so restoring
            // the tone first would hand the engine a path to nothing — a
            // modelless namamp, which is silence, on the one run where the
            // player's first impression is formed.
            // The coordinator, not the set: it pins the rig store to the
            // active profile, subscribes to profile switches and THEN calls
            // StartAll. Starting the set directly would restore a rig from
            // whichever profile the store happened to resolve, and would
            // never follow a switch.
            try { services.GetRequiredService<DotCharter.Services.Audio.Dsp.ProfileToneRigCoordinator>().Start(); }
            catch (Exception ex)
            {
                logger.Warning(AppLogCategory.Audio, "Tone session service failed to start.", ex);
            }

            // The chart synth's instrument: moves the app-wide choice into
            // the active profile once, then follows profile switches and song tones.
            try
            {
                AppShutdown.ChartSynthInstruments = services.GetRequiredService<DotCharter.Services.Audio.ChartSynth.ChartSynthInstrumentCoordinator>();
                AppShutdown.ChartSynthInstruments.Start();
            }
            catch (Exception ex)
            {
                logger.Warning(AppLogCategory.Audio, "Chart synth instrument coordinator failed to start.", ex);
            }
        });

    /// <summary>
    ///     Restores a configured MIDI controller after first paint, even if neither rig editor is
    ///     opened during this session.
    /// </summary>
    private static void RestoreRigMidiAfterFirstPaint(IServiceProvider services, string? device, IAppLogger logger)
    {
        if (string.IsNullOrWhiteSpace(device)) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            try { _ = services.GetRequiredService<Tone.UI.ViewModels.PlayMode.PedalboardViewModel>().MidiControls; }
            catch (Exception ex) { logger.Warning(AppLogCategory.Audio, "Rig MIDI controller failed to start.", ex); }
        }, Avalonia.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    ///     A line every few minutes with the GC heap and private bytes, so a log from a session that
    ///     grows shows whether managed or native memory grew.
    /// </summary>
    private void StartProcessMemoryLog(IAppLogger logger)
    {
        var memoryLog = new Diagnostics.ProcessMemoryLog(logger, () => Environment.TickCount64, ReadProcessMemory);
        memoryLog.Start();
        processWideUnhooks.Add(memoryLog.Dispose);
    }

    /// <summary>The numbers <see cref="Diagnostics.ProcessMemoryLog" /> writes; here because the
    /// composition root is the UI code that may read the process.</summary>
    internal static Diagnostics.ProcessMemoryReading ReadProcessMemory()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        return new Diagnostics.ProcessMemoryReading(GC.GetTotalMemory(false), GC.GetGCMemoryInfo().TotalCommittedBytes,
            process.PrivateMemorySize64, process.WorkingSet64);
    }

    /// <summary>Install-level chores at every start, off the UI thread: the split-install cleanup and a tonelab RS_ASIO.ini a crash left swapped.</summary>
    /// <summary>
    ///     AI apps (MCP): the pipe opens only when Settings ▸ Online &amp; AI turned them on; while the
    ///     setting is off no pipe exists. The settings tab turns it on and off after startup.
    /// </summary>
    private void StartAiAppsIfOn(AppConfig appConfig)
    {
        if (appConfig.McpEnabled && currentServices()?.GetService<DotCharter.Services.Online.AiApps.IAiAppServer>() is { } aiApps)
            aiApps.Start();
    }

    /// <summary>
    ///     The keys in appconfig.json were set before and are empty now. The log
    ///     alone was not enough, so the status bar says it once, after the window opened.
    /// </summary>
    private void ShowKeysRemovedNotice()
    {
        if (currentServices() is not { } services || services.GetService<ILocalizationService>() is not { } localization) return;
        if (DotCharter.Services.Library.LibraryReadErrorText.KeysRemovedNotice(localization) is { } notice)
            services.GetService<DotCharter.Services.State.ProjectState>()?.SetMessage(notice, DotCharter.Services.State.StatusSeverity.Warning);
    }

    private void StartStartupChores()
    {
        // After the window has opened and laid out: the notice must not be the first thing overwritten.
        Avalonia.Threading.Dispatcher.UIThread.Post(ShowKeysRemovedNotice, Avalonia.Threading.DispatcherPriority.Background);
        var logger = currentServices()?.GetService<IAppLogger>();
        _ = DotCharter.Tone.Audio.Tonelab.TonelabGameLauncher.RestoreLeftIniAtStartup(logger);
        DotCharter.Services.Update.SplitInstallCleanup.StartAtStartup(logger);
    }
}

/// <summary>The boot clock's stamps, in milliseconds since the boot began, and the two log lines they make.</summary>
internal readonly record struct StartupPhaseTimes(long DiBuiltMs, long ServicesReadyMs, long ViewModelMs, long KeybindsMs)
{
    public long WindowCtorMs { get; init; }

    public long WindowConstructedMs { get; init; }

    /// <summary>The human-readable line, written once the window is constructed.</summary>
    public string StartupLine() =>
        $"Startup: DI build {DiBuiltMs} ms, services wired {ServicesReadyMs} ms, " +
        $"view-model graph {ViewModelMs - ServicesReadyMs} ms, keybinds {KeybindsMs - ViewModelMs} ms, " +
        $"window ctor {WindowCtorMs - KeybindsMs} ms, " +
        $"data-context bind {WindowConstructedMs - WindowCtorMs} ms, window constructed at {WindowConstructedMs} ms.";

    /// <summary>The machine-readable line the startup perf gate and the release smoke read; extend, don't reformat.</summary>
    public string PhasesLine(long openedMs, long interactiveMs) =>
        $"StartupPhases: di={DiBuiltMs} services={ServicesReadyMs} " +
        $"vmGraph={ViewModelMs - ServicesReadyMs} keybinds={KeybindsMs - ViewModelMs} " +
        $"windowCtor={WindowCtorMs - KeybindsMs} " +
        $"bind={WindowConstructedMs - WindowCtorMs} windowConstructed={WindowConstructedMs} " +
        $"opened={openedMs} interactive={interactiveMs} " +
        $"r2r={Diagnostics.ReadyToRunProbe.Describe()} {Diagnostics.StartupGcHold.Describe()}";
}
