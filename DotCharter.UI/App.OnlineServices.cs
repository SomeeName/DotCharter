// Composition root, online slice: the TONE3000 NAM-capture stack and its settings
// view model, plus GitHub sign-in + the app update service. The account/scoreboard/
// social backend and its token stores are not part of the app.

using DotCharter.Mcp;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.UI;

internal static class AppOnlineServices
{
    internal static void AddOnlineServices(IServiceCollection services)
    {
        // TONE3000 NAM-capture browser (0.16): OAuth PKCE sign-in (DPAPI
        // session, loopback callback on port 47821 — in the firewall-allowed
        // range), the API client (public search; Bearer downloads) and the
        // local capture library under %APPDATA%/DotCharter/models/nam. The
        // native "namamp" playback module lands with Wave 3 (ABI v22); until
        // then the pedalboard's "Load into rig" renders disabled.
        services.AddSingleton<DotCharter.Tone.Online.Tone3000.ITone3000TokenStore>(sp =>
            new DotCharter.Tone.Online.Tone3000.DpapiTone3000TokenStore(sp.GetService<IAppLogger>()));
        services.AddSingleton<DotCharter.Tone.Online.Tone3000.ITone3000AuthService>(sp =>
            new DotCharter.Tone.Online.Tone3000.Tone3000AuthService(
                () => sp.GetRequiredService<IConfigurationService>().LoadAppConfig(),
                sp.GetRequiredService<DotCharter.Tone.Online.Tone3000.ITone3000TokenStore>(),
                sp.GetService<IAppLogger>()));
        services.AddSingleton<DotCharter.Tone.Online.Tone3000.ITone3000Service>(sp =>
            new DotCharter.Tone.Online.Tone3000.Tone3000Client(
                ct => sp.GetRequiredService<DotCharter.Tone.Online.Tone3000.ITone3000AuthService>()
                    .GetAccessTokenAsync(ct),
                sp.GetService<IAppLogger>()));
        services.AddSingleton<DotCharter.Tone.Online.Tone3000.INamCaptureLibrary>(sp =>
            new DotCharter.Tone.Online.Tone3000.NamCaptureLibrary(
                sp.GetRequiredService<DotCharter.Tone.Online.Tone3000.ITone3000Service>(),
                sp.GetService<IAppLogger>()));


        // Auto-update + GitHub sign-in (0.12.5): DPAPI token store, Device
        // Flow / PAT auth and the GitHub releases update checker. The token
        // provider hook is what makes authenticated (private-repo) update
        // checks work once the user signs in under Settings → Updates. The feed is the
        // public repo unless a loaded plugin registered its own IUpdateFeed.
        services.AddSingleton<DotCharter.Services.Update.GitHubTokenStore>(_ =>
            new DotCharter.Services.Update.GitHubTokenStore());
        services.AddSingleton<DotCharter.Services.Update.IGitHubAuthService>(sp =>
            new DotCharter.Services.Update.GitHubAuthService(
                sp.GetRequiredService<DotCharter.Services.Update.GitHubTokenStore>(),
                sp.GetService<IAppLogger>()));
        services.AddSingleton<DotCharter.Services.Update.IAppUpdateService>(sp =>
            DotCharter.Services.Update.GitHubUpdateService.For(
                DotCharter.Services.Update.UpdateFeed.Select(sp.GetServices<DotCharter.Services.Update.IUpdateFeed>()),
                System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0),
                () => sp.GetRequiredService<DotCharter.Services.Update.IGitHubAuthService>().GetToken(),
                sp.GetService<IAppLogger>(), currentVersionText: DotCharter.Services.Infrastructure.AppVersionInfo.Current));
        // Files published on the app's own private releases (the 13 s BS-RoFormer SW stem
        // model), downloaded with the same sign-in and the same asset endpoint as an
        // update. Stem models reach it through StemModelManager.
        services.AddSingleton<DotCharter.Services.Update.IGitHubReleaseAssetDownloader>(sp =>
            DotCharter.Services.Update.GitHubReleaseAssetDownloader.For(
                sp.GetRequiredService<DotCharter.Services.Update.IGitHubAuthService>(),
                sp.GetService<IAppLogger>(),
                appVersion: null));

        // AI apps (MCP): proposals wait in ChartProposalHost for the charter; DotCharterMcpServer
        // serves the tools; McpPipeHost opens the pipe the bridge exe connects to. McpAppServer
        // owns the host and is IDisposable and IAsyncDisposable. The pipe is open only while
        // Settings ▸ Online & AI has AI apps on (AppConfig.McpEnabled; the tab's Save applies it).
        services.AddChartProposalHost();
        // The Issues tab's "AI proposals" block drives the host: it lists, applies and rejects.
        // The app's own audio commands an accepted proposal runs (attach audio, audio from YouTube when the build has it,
        // separate stems from the cache first); the proposals block and the MCP server share them.
        services.AddSingleton<DotCharter.Services.Editing.Proposals.IProjectMediaCommands>(sp => new ViewModels.Shell.ProjectMediaCommands(
            sp.GetRequiredService<DotCharter.Services.Session.IProjectSessionService>(),
            sp.GetRequiredService<DotCharter.Services.State.ProjectState>(),
            sp.GetRequiredService<ViewModels.Shell.StemSeparationViewModel>,
            sp.GetService<DotCharter.Services.Audio.StemSeparation.Cache.StemCacheCoordinator>(),
            sp.GetService<DotCharter.Presentation.Screens.Dialogs.YoutubeAudioLauncher>()));
        services.AddSingleton<ViewModels.Editor.Inspector.ChartProposalsViewModel>();
        if (OperatingSystem.IsWindows()) AddAiAppServer(services);
    }

    /// <summary>The MCP server and its named pipe: Windows only, like the pipe's ACL.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static void AddAiAppServer(IServiceCollection services)
    {
        UI.Services.McpChartImages.Register(services);
        services.AddSingleton<DotCharter.Services.Online.AiApps.IAiAppServer>(sp =>
        {
            var logger = sp.GetService<IAppLogger>();
            var config = sp.GetRequiredService<DotCharter.Services.Infrastructure.Configuration.IConfigurationService>();
            // A link group made over MCP is held equal under the editor's rule (the spacing gap setting).
            DotCharter.Core.Linking.MeasureContentOptions LinkRule() => DotCharter.Services.Editing.Linking.LinkSuggestionFinder.RuleFor(config.LoadAppConfig());
            // The Mixer tab's own view models, resolved on the first mixer call.
            var mixer = new ViewModels.Editor.Inspector.MixerMcpBridge(sp.GetRequiredService<ViewModels.Editor.TransportViewModel>,
                sp.GetRequiredService<ViewModels.Editor.StemMixerViewModel>);
            var server = new DotCharterMcpServer(
                sp.GetRequiredService<DotCharter.Tone.Diagnostics.IUiDispatcher>(),
                UI.Services.McpAppStateSource.OpenChart(sp),
                sp.GetRequiredService<DotCharter.Services.Editing.Proposals.ChartProposalHost>(),
                sp.GetRequiredService<DotCharter.Services.Editing.Quality.ChartQualityReporter>(),
                logger,
                LinkRule,
                config.LoadAppConfig,
                sp.GetRequiredService<DotCharter.Services.Export.IRocksmithProjectExporter>(),
                mixer,
                // The tempo map's suggestions run the dialogs' own services on the audio the dialogs read.
                new DotCharter.Mcp.Tools.McpTempoSources(
                    sp.GetRequiredService<DotCharter.Services.Editing.Tempo.Estimate.ITempoEstimateService>(),
                    sp.GetRequiredService<DotCharter.Services.Editing.Tempo.RecordingAlignment.IRecordingAlignmentService>(),
                    () => sp.GetRequiredService<DotCharter.Tone.Audio.Abstractions.IPlaybackTransport>().CurrentAudioPath,
                    config),
                // The riff steps and get_riffs read and change the Riff library panel's own library.
                sp.GetRequiredService<DotCharter.Services.Editing.Catalog.IPhraseCatalogService>(),
                sp.GetRequiredService<DotCharter.Services.Editing.Proposals.IProjectMediaCommands>(),
                sp.GetRequiredService<DotCharter.Services.Package.DcSong.IDcSongExporter>(),
                sp.GetRequiredService<DotCharter.Services.Ai.Match.IOfflineRigHost>(),
                sp.GetRequiredService<IMcpChartImages>(), UI.Services.McpTonelabAccess.Renderer(sp, logger), UI.Services.McpTonelabAccess.GameSession(sp));
            return new McpAppServer(new McpPipeHost(server), logger, ownsHost: true);
        });
    }
}
