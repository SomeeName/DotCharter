// The App itself: the Avalonia lifecycle hooks (Initialize, OnFrameworkInitializationCompleted) that run the startup collaborators, the isolated teardown and ConfigureServices, the root the slices hang off.
using Avalonia;
using Avalonia.Markup.Xaml;
using DotCharter.Rendering.Engines;
using DotCharter.Rendering.Vulkan;
using DotCharter.Services.Diagnostics;
using DotCharter.Tone.Diagnostics;
using DotCharter.Tone.Infrastructure.Shell;
using DotCharter.Tone.UI.Platform;
using DotCharter.UI.Platform;
using DotCharter.UI.Theming;
using Microsoft.Extensions.DependencyInjection;
using DotCharter.Services.Infrastructure.Shell;

namespace DotCharter.UI;

public partial class App : Application
{
    private readonly JsonConfigurationService _configService = JsonConfigurationService.ForApplication();
    private ServiceProvider? _serviceProvider;
    public static IServiceProvider? Services { get; private set; }

    /// <summary>
    ///     Registrations applied LAST in <see cref="ConfigureServices" />, so they replace the product's. The product
    ///     leaves it null; a test host sets it once to put a machine-wide resource behind a fake.
    /// </summary>
    internal static Action<IServiceCollection>? ComposeLast { get; set; }

    public override void Initialize()
    {
        // Before ANY markup is parsed: a tooltip that is opened without its
        // delay creates and destroys a popup host per hover, which is what
        // stutters the composed 2D timeline when the pointer sweeps a dense
        // rail. See Platform/ToolTipHoverPolicy.
        Platform.ToolTipHoverPolicy.Apply();
        Platform.SliderWheelPolicy.Apply();
        Platform.PopupBringIntoViewPolicy.Apply();
        Platform.PopupWheelPolicy.Apply(); Platform.SidewaysWheelPolicy.Apply();
        // The config and gear-catalogue warmup runs on a worker while App.axaml is parsed.
        AppStartupSequence.Prewarm(_configService);
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>
    ///     Boots the app through <see cref="AppStartupSequence" />: the container first, then
    ///     <see cref="Services" />, then the rest of the startup (crash hooks, theme, culture, the shell
    ///     and the main window). Startup order and timing rules: docs/agents/ui/rendering-perf-detail.md.
    /// </summary>
    public override void OnFrameworkInitializationCompleted()
    {
        var startup = new AppStartupSequence(_configService, _processWideUnhooks, () => Services);
        _serviceProvider = startup.BuildContainer();
        Services = _serviceProvider;
        startup.Run(Services, ApplicationLifetime, () => AppShutdown.ShutdownServices(_serviceProvider));
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// What <see cref="OnFrameworkInitializationCompleted"/> hooked into
    /// PROCESS-wide state (AppDomain / TaskScheduler events, the console
    /// writers, <c>ChartTheme.ThemeChanged</c>), as the actions that undo it.
    /// </summary>
    private readonly List<Action> _processWideUnhooks = [];

    /// <summary>
    /// Releases this App instance for a host that builds MORE THAN ONE App per
    /// process: undoes its process-wide hooks (newest first) and disposes its
    /// container. The product never calls it — it builds one App per process and
    /// leaves through <see cref="AppShutdown.ShutdownServices"/>.
    /// <para>
    /// The headless test session is that host: it is
    /// <c>AvaloniaTestIsolationLevel.PerTest</c>, so every dispatch boots a whole
    /// App and abandons it, and nothing ever disposed the container. Each
    /// abandoned App kept its <c>AppLogger</c> alive — two Serilog async pump
    /// THREADS and a one-second flush TIMER, which the process-wide timer queue
    /// roots — and through the logger's subscribers the entire app graph, its
    /// window and compositor included. The headless suite grew ~1 GB a minute,
    /// ~8 threads per test, until the run crawled (26 GB observed) and never
    /// finished. <c>HeadlessSessionFixture.Dispatch</c> calls this after every
    /// dispatch; <c>UI/IsolatedAppTeardownTests</c> pins it.
    /// </para>
    /// </summary>
    internal void ReleaseForIsolatedTeardown()
    {
        var provider = Interlocked.Exchange(ref _serviceProvider, null);
        if (provider != null && ReferenceEquals(Services, provider)) Services = null;
        AppShutdown.ReleaseProcessWideState(_processWideUnhooks, provider);
        // The UI's own static events: every subscriber left is a control or a
        // window of THIS app (the caller has already closed the windows it knew).
        global::DotCharter.UI.Services.UiScaleController.DropSubscribersForIsolatedTeardown();
        global::DotCharter.UI.Controls.Themes.ChartTheme.DropSubscribersForIsolatedTeardown();
    }

    /// <summary>
    ///     The composition root. Static and internal on purpose: it is the one
    ///     description of the whole object graph, and
    ///     <c>AppServiceGraphTests</c> builds it with
    ///     <c>ValidateOnBuild</c> so a missing registration, a cycle or a
    ///     captive dependency fails a test rather than a launch.
    /// </summary>
    /// <remarks>
    ///     <paramref name="configService" /> is the pre-created configuration
    ///     service whose first load was kicked off in <see cref="Initialize" />
    ///     — registering a fresh <see cref="JsonConfigurationService" /> here
    ///     would throw the warmup away.
    /// </remarks>
    internal static void ConfigureServices(
        IServiceCollection services, JsonConfigurationService configService, bool plugins = true)
    {
        // Rendering
        services.AddSingleton<IVulkanRenderService, VulkanRenderer>();
        // The five members a settings screen needs, without the rendering assembly.
        services.AddSingleton<DotCharter.Services.Infrastructure.Graphics.IGraphicsDeviceSettings>(sp =>
            new Platform.VulkanGraphicsDeviceSettings(sp.GetRequiredService<IVulkanRenderService>()));
        // The theme and the interface scale as Settings ▸ Appearance drives them, colours as hex strings.
        services.AddSingleton<DotCharter.Services.Infrastructure.Appearance.IAppearanceTheme>(sp =>
            new Platform.AppearanceTheme(sp.GetRequiredService<IThemeService>()));
        services.AddSingleton<DotCharter.Services.Infrastructure.Appearance.IInterfaceScale, Platform.InterfaceScale>();
        services.AddSingleton<Fretboard3DEngine>();
        // The first-run wizard's check of this computer: the renderer's device rule
        // and the audio wrapper's ABI gate, each asked without opening a device.
        services.AddSingleton<DotCharter.Services.Infrastructure.Graphics.IGpuRenderProbe, Platform.VulkanGpuRenderProbe>();
        services.AddSingleton<DotCharter.Tone.Audio.Abstractions.INativeEngineProbe, DotCharter.Tone.Audio.Engine.JuceNativeEngineProbe>();

        // Infrastructure.
        services.AddSingleton<IConfigurationService>(configService);
        // The same instance, seen through the slice DotCharter.Tone reads (the
        // logger, the tone rig, the audio host). Never a second config.
        services.AddSingleton<IRigConfigService>(configService);
        services.AddSingleton<IFileStorageService, DesktopFileStorageService>();
        // The OS shell and clipboard, and the documents shipped beside the exe:
        // the view models open URLs, folders and files through these instead of
        // starting processes themselves.
        services.AddSingleton<IShellLauncher, DesktopShellLauncher>();
        services.AddSingleton<ISystemClipboard, AvaloniaSystemClipboard>();
        services.AddSingleton<IApplicationCloser, DesktopApplicationCloser>();
        services.AddSingleton<IMainWindowHandle, DesktopMainWindowHandle>();
        services.AddSingleton<IBundledDocuments, BundledDocuments>();
        // Where the export/import dialogs read and write around their services.
        services.AddSingleton<IExportTargetWriter, ExportTargetWriter>();
        services.AddSingleton<DotCharter.Services.Infrastructure.Backup.IConfigBackupService>(
            _ => new DotCharter.Services.Infrastructure.Backup.ConfigBackupService());
        services.AddSingleton<IDiagnosticsBundleExporter>(
            _ => new DiagnosticsBundleExporter());
        services.AddSingleton<IProjectDocumentService, ProjectDocumentService>();
        services.AddSingleton<IAppLogger, AppLogger>();
        services.AddSingleton<ILocalizationService>(_ => LocalizationService.Instance);

        // Status-bar / diagnostics — must come *after* IAppLogger because it
        // subscribes to LogEmitted to surface warnings + errors in the UI.
        services.AddSingleton<IUiDispatcher, AvaloniaUiDispatcher>();
        services.AddSingleton<IStatusBarService>(sp =>
            new StatusBarService(
                sp.GetRequiredService<IUiDispatcher>(),
                sp.GetService<IAppLogger>()));

        // Plugins first: a package source must precede .dcsong in the scan order,
        // and IPackageFeatures defaults to none when nothing registered it.
        AppPlugins.AddPlugins(
            services, plugins ? DotCharter.Services.Plugins.PluginLoader.Declared(typeof(App).Assembly) : []);

        // Everything else, in registration ORDER - each block is one static class
        // beside App in its own App.*.cs file, named for what it holds. The order
        // is part of the contract: IArrangementRule and IEditorTool are injected
        // as one IEnumerable<T> and the container hands them over as registered.
        AppAudioServices.AddAudioServices(services);
        AppEditingServices.AddEditingServices(services);
        AppValidationServices.AddValidationServices(services);
        AppGameplayServices.AddGameplayServices(services);
        AppOnlineServices.AddOnlineServices(services);
        AppAiServices.AddAiServices(services);
        AppMatchServices.AddMatchServices(services);
        AppStateServices.AddStateServices(services);
        AppViewModelServices.AddViewModelServices(services);
        Views.Shell.ScreenShellModule.Register(services);
        Presentation.Screens.Settings.SettingsModule.Register(services);
        Presentation.Screens.Home.HomeModule.Register(services);
        Presentation.Screens.Onboarding.OnboardingModule.Register(services);
        Presentation.Screens.Editor.EditorModule.Register(services);

        // The shell IS the navigation seam Home's cards reach through. One
        // instance, resolved lazily so the window's view model is not built
        // twice — see MainWindowViewModel.Destinations.cs.
        services.AddSingleton<Presentation.Contracts.Shell.IShellDestinations>(
            sp => sp.GetRequiredService<ViewModels.Shell.MainWindowViewModel>());
        // …and the keyboard-shortcuts seam: the palette catalog needs the shell.
        services.AddSingleton<Presentation.Contracts.Shell.IShortcutCatalog>(
            sp => sp.GetRequiredService<ViewModels.Shell.MainWindowViewModel>());
        ComposeLast?.Invoke(services);
    }
}
