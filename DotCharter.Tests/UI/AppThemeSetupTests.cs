using DotCharter.UI;
using DotCharter.UI.Theming;

namespace DotCharter.Tests.UI;

/// <summary>The overrides <see cref="AppThemeSetup" /> lays over the one theme at startup.</summary>
public sealed class AppThemeSetupTests
{
    [Fact]
    public void TheStringPreset_WinsOverAFreeFormOverride_AndTheOtherOverridesStay()
    {
        var preset = StringColorPresets.GetOverrides("okabe-ito");
        var stringKey = preset.Keys.First();
        var config = new AppConfig
        {
            StringColorPresetId = "okabe-ito",
            ThemeColorOverrides = new Dictionary<string, string> { [stringKey] = "#000000", ["AccentBrush"] = "#123456" },
        };

        var overrides = AppThemeSetup.StartupOverrides(config);

        Assert.Equal(preset[stringKey], overrides[stringKey]);
        Assert.Equal("#123456", overrides["AccentBrush"]);
        Assert.Equal(preset.Count + 1, overrides.Count);
    }

    [Fact]
    public void TheSavedOverrides_AreCopied_NeverChanged()
    {
        var preset = StringColorPresets.GetOverrides("okabe-ito");
        var config = new AppConfig { StringColorPresetId = "okabe-ito", ThemeColorOverrides = [] };

        var overrides = AppThemeSetup.StartupOverrides(config);

        Assert.NotEmpty(preset);
        Assert.Empty(config.ThemeColorOverrides);
        Assert.NotSame(config.ThemeColorOverrides, overrides);
    }
}
