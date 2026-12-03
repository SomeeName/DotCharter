using Avalonia.Media;
using DotCharter.UI.Controls.Themes;
using DotCharter.UI.Platform;
using DotCharter.UI.Theming;

namespace DotCharter.Tests.UI.Theming;

/// <summary>
///     #1087: the 8th string has its own colour setting. Left unset it keeps today's colour, a
///     darker shade of the 7th; once set, slot 7 of both the 2D and the 3D palette is that colour
///     and no longer follows the 7th. The palettes are filled into local arrays here, so the test
///     never repaints the app-wide <see cref="ChartTheme" /> state other tests read.
/// </summary>
public sealed class EighthStringColorTests
{
    private static readonly Color Teal = Color.Parse("#FF1ABC9C");

    private static (Color[] Palette2D, Color[] Palette3D) Palettes(IThemeService theme)
    {
        var palette2D = new Color[StringColorSlots.SlotCount];
        var palette3D = new Color[StringColorSlots.SlotCount];
        ChartTheme.FillStringPalettes(theme, palette2D, palette3D);
        return (palette2D, palette3D);
    }

    private static void AssertEighth(IThemeService theme, Color expected)
    {
        var (palette2D, palette3D) = Palettes(theme);
        Assert.Equal(expected, palette2D[StringColorSlots.EighthStringSlot]);
        Assert.Equal(expected, palette3D[StringColorSlots.EighthStringSlot]);
    }

    [Fact]
    public void Unset_KeepsTheColourDerivedFromTheSeventh_OnBothPalettes()
    {
        var theme = new ThemeService();

        Assert.False(theme.CurrentColors.ContainsKey(ThemeTokens.StringEighth));
        var seventh = theme.GetColor(ThemeTokens.StringExtra);
        AssertEighth(theme, ChartTheme.EighthStringColorFrom(seventh));
        // Today's default: #C8C8C8 at 60 %.
        AssertEighth(theme, Color.FromArgb(0xFF, 0x78, 0x78, 0x78));
    }

    [Fact]
    public void Set_MovesSlotSevenOnBothPalettes()
    {
        var theme = new ThemeService();
        theme.SetColor(ThemeTokens.StringEighth, Teal);

        AssertEighth(theme, Teal);
        var (palette2D, _) = Palettes(theme);
        Assert.Equal(theme.GetColor(ThemeTokens.StringExtra), palette2D[StringColorSlots.SeventhStringSlot]);
    }

    [Fact]
    public void ChangingTheSeventh_MovesAnUnsetEighth_ButNotASetOne()
    {
        var grey = Color.Parse("#FF808080");
        var unset = new ThemeService();
        unset.SetColor(ThemeTokens.StringExtra, grey);
        AssertEighth(unset, ChartTheme.EighthStringColorFrom(grey));

        var set = new ThemeService();
        set.SetColor(ThemeTokens.StringEighth, Teal);
        set.SetColor(ThemeTokens.StringExtra, grey);
        AssertEighth(set, Teal);
    }

    [Fact]
    public void APaletteWithoutAnEighthColour_KeepsItDerived_FromThePalettesSeventh()
    {
        var overrides = StringColorPresets.GetOverrides("okabe-ito");
        Assert.False(overrides.ContainsKey(ThemeTokens.StringEighth));

        var theme = new ThemeService();
        theme.ApplyPreset(ThemePresets.Default, overrides);

        var seventh = Color.Parse(overrides[ThemeTokens.StringExtra]);
        AssertEighth(theme, ChartTheme.EighthStringColorFrom(seventh));
        Assert.True(StringColorPresets.IsStringToken(ThemeTokens.StringEighth));
    }

    [Fact]
    public void ASetEighth_IsSaved_AndRestored_ButAnUnsetOneIsNot()
    {
        var theme = new ThemeService();
        Assert.DoesNotContain(ThemeTokens.StringEighth,
            ThemeOverrides.FreeForm(theme.CurrentColors, theme.CurrentPreset.Colors, excludeStringTokens: false).Keys);

        theme.SetColor(ThemeTokens.StringEighth, Teal);
        var saved = ThemeOverrides.FreeForm(theme.CurrentColors, theme.CurrentPreset.Colors, excludeStringTokens: false);
        Assert.Equal("#FF1ABC9C", saved[ThemeTokens.StringEighth], ignoreCase: true);

        var reloaded = new ThemeService();
        reloaded.ApplyPreset(ThemePresets.Default, saved);
        AssertEighth(reloaded, Teal);

        // Reset to the theme drops the user's choice: back to the derived colour.
        reloaded.ApplyPreset(ThemePresets.Default);
        AssertEighth(reloaded, ChartTheme.EighthStringColorFrom(reloaded.GetColor(ThemeTokens.StringExtra)));
    }

    [Fact]
    public void TheSettingsList_ShowsTheEighthRightAfterTheSeventh_WithTheDerivedColour()
    {
        var appearance = new AppearanceTheme(new ThemeService());
        var keys = appearance.Tokens.Select(t => t.Key).ToList();
        var seventh = keys.IndexOf(ThemeTokens.StringExtra);

        Assert.Equal(ThemeTokens.StringEighth, keys[seventh + 1]);
        Assert.Equal("ThemeTokenGroup_Strings", appearance.Tokens[seventh + 1].GroupKey);
        Assert.Equal("ThemeToken_StringEighth", appearance.Tokens[seventh + 1].NameKey);
        Assert.Equal("#787878", appearance.GetHex(ThemeTokens.StringEighth));
        Assert.DoesNotContain(ThemeTokens.StringEighth, ThemeTokens.All);
    }
}
