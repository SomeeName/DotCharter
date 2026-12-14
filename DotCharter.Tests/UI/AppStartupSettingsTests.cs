using DotCharter.UI;

namespace DotCharter.Tests.UI;

/// <summary>The saved settings <see cref="AppStartupSettings" /> copies into <see cref="ProjectState" /> at startup.</summary>
public sealed class AppStartupSettingsTests
{
    [Fact]
    public void TheGraphicsToggles_FollowTheSavedConfig()
    {
        var state = new ProjectState();
        var config = new AppConfig
        {
            EnableBloom = !state.EnableBloom,
            EnableDepthFog = !state.EnableDepthFog,
            EnableFilmicTonemap = !state.EnableFilmicTonemap,
            EnableNoteHitExplosions = !state.EnableNoteHitExplosions,
        };

        AppStartupSettings.MirrorGraphicsToggles(state, config);

        Assert.Equal(config.EnableBloom, state.EnableBloom);
        Assert.Equal(config.EnableDepthFog, state.EnableDepthFog);
        Assert.Equal(config.EnableFilmicTonemap, state.EnableFilmicTonemap);
        Assert.Equal(config.EnableNoteHitExplosions, state.EnableNoteHitExplosions);
    }

    [Fact]
    public void TheHighwaySettings_AreClamped_AndTheGlobalOverrideWins()
    {
        var state = new ProjectState();
        var config = new AppConfig
        {
            HighwayScrollSpeedOverrideEnabled = true,
            HighwayScrollSpeed = 1.5,
            AnchorPreviewLeadMs = int.MaxValue,
        };

        AppStartupSettings.MirrorHighway(state, config);

        Assert.Equal(1.5f, state.HighwayScrollSpeed, 3);
        Assert.Equal(DotCharter.Core.Graphics.GraphicsSettingsPolicy.ClampAnchorPreviewLeadMs(int.MaxValue), state.AnchorPreviewLeadMs);
        Assert.True(state.AnchorPreviewLeadMs < int.MaxValue);
    }
}
