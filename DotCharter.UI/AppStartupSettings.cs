// The startup copy of the saved settings into the places that read them each frame: ProjectState, the render statics and the Vulkan renderer.
using DotCharter.Rendering.Vulkan;
using Microsoft.Extensions.DependencyInjection;
using ProjectState = DotCharter.Services.State.ProjectState;

namespace DotCharter.UI;

/// <summary>Mirrors <see cref="AppConfig" /> into the in-memory state the editor and the renderers read, once at startup.</summary>
internal static class AppStartupSettings
{
    /// <summary>Everything, in startup order: the graphics toggles, the lefty flip, the highway and the renderer.</summary>
    internal static void Mirror(IServiceProvider services, ProjectState projectState, AppConfig appConfig)
    {
        MirrorGraphicsToggles(projectState, appConfig);
        // v0.34 lefty flip: PROFILE-level, not AppConfig — lefties are lefty on
        // every machine they play (the flag rides profile.json, incl. the
        // roaming/export bundle). Mirrored here at startup and re-staged on
        // every profile switch or flag change (SetLeftyFlip raises the event).
        var profilesForLefty = services.GetRequiredService<
            DotCharter.Services.Gameplay.Profiles.IPlayerProfileService>();
        projectState.LeftyFlip = profilesForLefty.ActiveProfile.LeftyFlip;
        profilesForLefty.ActiveProfileChanged += p => projectState.LeftyFlip = p.LeftyFlip;
        MirrorHighway(projectState, appConfig);
        MirrorRenderStatics(appConfig);
        // Present mode + MSAA: recorded before the renderer initializes; the
        // first swapchain/pipeline creation already honours them (clamped to
        // surface/device support).
        var vulkanService = services.GetRequiredService<IVulkanRenderService>();
        vulkanService.SetPresentMode(appConfig.PresentMode);
        vulkanService.SetMsaaSamples(appConfig.MsaaSamples);
        vulkanService.SetRenderScalePercent(appConfig.RenderScalePercent);
    }

    /// <summary>The effect and readability toggles plus the editor preferences.</summary>
    internal static void MirrorGraphicsToggles(ProjectState projectState, AppConfig appConfig)
    {
        // Settings → Graphics (0.14.2): the effect/readability toggles persist
        // in AppConfig; mirror them into the in-memory UserSettings the 3D
        // snapshot reads each frame. Display settings (render scale / fps cap /
        // present mode / MSAA) are consumed by the renderer + render loop.
        projectState.EnableNoteHitExplosions = appConfig.EnableNoteHitExplosions;
        projectState.EnableHighwayNearFade = appConfig.EnableHighwayNearFade;
        projectState.EnableShowlightBeams = appConfig.EnableShowlightBeams;
        projectState.EnableShowlightFog = appConfig.EnableShowlightFog;
        projectState.EnableAnchorPreview = appConfig.EnableAnchorPreview;
        projectState.EnableAnchorSweep = appConfig.EnableAnchorSweep;
        projectState.EnableBeatPulse = appConfig.EnableBeatPulse;
        projectState.EnableDepthFog = appConfig.EnableDepthFog;
        projectState.EnableVignette = appConfig.EnableVignette;
        projectState.EnableEnhancedHitFeedback = appConfig.EnableEnhancedHitFeedback;
        projectState.EnableCrowdBackground = appConfig.EnableCrowdBackground;
        projectState.EnableHighwayLighting = appConfig.EnableHighwayLighting;
        projectState.EnableBloom = appConfig.EnableBloom;
        projectState.EnableStringShimmer = appConfig.EnableStringShimmer;
        projectState.EnableHitSparks = appConfig.EnableHitSparks;
        projectState.EnableFilmicTonemap = appConfig.EnableFilmicTonemap;
        projectState.ApplyEditorPreferences(appConfig);
    }

    /// <summary>The anchor preview lead, the highway pace, its board length and the camera fill, clamped.</summary>
    internal static void MirrorHighway(ProjectState projectState, AppConfig appConfig)
    {
        projectState.AnchorPreviewLeadMs =
            Core.Graphics.GraphicsSettingsPolicy.ClampAnchorPreviewLeadMs(
                appConfig.AnchorPreviewLeadMs);
        // Highway pace + board length. The editor preview has no "playthrough",
        // so the per-run slot is null here: the global override wins if the user
        // set one, otherwise the active chart's own value is applied when a
        // project loads (Play Mode resolves it again per run).
        projectState.HighwayScrollSpeed = Core.Graphics.HighwaySpeedPolicy.ResolveScrollSpeed(
            perRun: null,
            globalOverride: appConfig.HighwayScrollSpeedOverrideEnabled
                ? (float)appConfig.HighwayScrollSpeed
                : null,
            chartValue: null);
        projectState.HighwayDrawDistanceZ =
            Core.Graphics.HighwaySpeedPolicy.ClampDrawDistanceZ((float)appConfig.HighwayDrawDistanceZ);
        projectState.Preview3DCameraFill =
            Core.Graphics.GraphicsSettingsPolicy.ClampCameraFillPercent(appConfig.Preview3DCameraFill);
    }

    private static void MirrorRenderStatics(AppConfig appConfig)
    {
        // Render-loop pacing (fps cap + paused trickle) reads these volatile
        // statics each iteration; the setters clamp.
        Controls.Preview3DPacing.MaxFps = appConfig.MaxFps;
        Controls.Preview3DPacing.IdleFps = appConfig.IdleFps;
        // Visual lead (display-latency compensation): trims the composed path's
        // measured value.
        Controls.VisualLeadTiming.LeadTrimMs =
            Math.Clamp(appConfig.VisualLeadMs, 0, Controls.VisualLeadTiming.MaxLeadMs);
        // 2D timeline visuals (0.14.3): the timeline layers read this static
        // channel once per frame.
        Controls.Timeline2DVisuals.PolishEnabled = appConfig.Timeline2DPolishEnabled;
        Controls.Timeline2DVisuals.LaneTintEnabled = appConfig.Timeline2DLaneTint;
        // Gameplay tone HUD: the 3D HUD reads this static channel per frame.
        Rendering.Data.GameplayToneHud.Enabled = appConfig.ShowGameplayToneHud;
    }
}
