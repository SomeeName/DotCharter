using DotCharter.UI;

namespace DotCharter.Tests.UI;

/// <summary>The startup language: <see cref="AppCultureSetup" />.</summary>
public sealed class AppCultureSetupTests
{
    [Fact]
    public void TheConfiguredCulture_IsApplied()
    {
        var localization = FakeLocalization.English();

        AppCultureSetup.Apply(localization, " de-DE ", Path.GetTempPath());

        Assert.Equal("de-DE", localization.ConfiguredCulture);
    }

    [Fact]
    public void CommunityPacks_LiveInTheLanguagesFolderUnderTheConfigRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "dc-config-root");

        Assert.Equal(Path.Combine(root, "languages"), AppCultureSetup.CommunityLanguagesFolder(root));
    }
}
