using System.Xml.Linq;
using DotCharter.Presentation.Screens.Settings;
using DotCharter.UI.ViewModels.PlayMode;

namespace DotCharter.Tests.UI;

/// <summary>
///     Structure guards for the Play Mode settings window (§6.5, rebuilt in #1095),
///     asserted against the real XAML parsed as XML: no Avalonia platform, no
///     headless session. Whether every section really MEASURES is in
///     <c>Perf/PlayModeScreensUiPerfSmokeTests</c>; which rows each section shows
///     and how it saves is in <c>CuratedSettingsViewModelTests</c>.
/// </summary>
public sealed class GameplaySettingsModalTests
{
    private const string OverlayName = "GameplaySettingsOverlay";

    /// <summary>
    ///     The window dims the screen through the SHARED scrim class and never
    ///     paints a backdrop of its own: a second scrim brush would double the
    ///     dimming and stop tracking the shared token. The alpha band itself is
    ///     <see cref="FireTokenValueTests" />' job.
    /// </summary>
    [Fact]
    public void TheModal_DimsThroughTheSharedScrimClass()
    {
        var overlay = Overlay();

        Assert.Contains(overlay.Descendants(),
            e => e.Name.LocalName == "Border"
                 && (e.Attribute("Classes")?.Value.Split(' ') ?? []).Contains("FireOverlayScrim"));

        var ownBackdrop = overlay.DescendantsAndSelf()
            .SelectMany(e => e.Attributes())
            .Where(a => a.Name.LocalName == "Background")
            .Select(a => a.Value)
            .Where(v => v.Contains("Scrim", StringComparison.OrdinalIgnoreCase) ||
                        v.Contains("FireOverlayFill", StringComparison.Ordinal))
            .ToList();
        Assert.True(ownBackdrop.Count == 0,
            "the settings window paints its own backdrop (" + string.Join(", ", ownBackdrop) +
            ") beside Border.FireOverlayScrim");
    }

    /// <summary>The three regions of the mockup: a 230 px rail, the content pane
    /// and a footer, inside a 1020 × 660 card that does not reflow. The rail and
    /// the footer do not scroll.</summary>
    [Fact]
    public void TheModal_IsAThreeRegionCardAtTheMockupsSize()
    {
        var card = Named(Overlay(), "GameplaySettingsOverlayCard");

        Assert.Equal("1020", card.Attribute("Width")?.Value);
        Assert.Equal("660", card.Attribute("Height")?.Value);
        Assert.Contains("FireScreen", card.Attribute("Classes")?.Value ?? "");

        var columns = card.Elements().First(e => e.Name.LocalName == "Grid");
        Assert.Equal("230,*", columns.Attribute("ColumnDefinitions")?.Value);

        Assert.Contains(card.Descendants(), e => (e.Attribute("Classes")?.Value ?? "").Contains("FireRail"));
        Assert.Contains(card.Descendants(), e => (e.Attribute("Classes")?.Value ?? "").Contains("FireFooter"));
        Assert.DoesNotContain(
            card.Descendants().Where(e => e.Name.LocalName == "ScrollViewer"),
            sv => sv.Ancestors().Any(a => (a.Attribute("Classes")?.Value ?? "").Contains("FireRail")
                                          || (a.Attribute("Classes")?.Value ?? "").Contains("FireFooter")));
    }

    /// <summary>
    ///     Every section is drawn by the Settings view of the page it is named
    ///     after, over that page's tab, so a row looks, reads and saves the same
    ///     here as in Settings. A section that drew its own copy of a row would
    ///     drift from Settings the way the old panes did.
    /// </summary>
    [Theory]
    [InlineData("GameSettingsPlayPane", "IsPlay", "PlaySettingsView:PlayTab")]
    [InlineData("GameSettingsDisplayPane", "IsDisplay", "AppearanceSettingsView:AppearanceTab", "GraphicsSettingsView:GraphicsTab")]
    [InlineData("GameSettingsAudioPane", "IsAudio", "AudioSettingsView:AudioTab")]
    [InlineData("GameSettingsKeybindsPane", "IsKeybinds", "KeybindsSettingsView:KeybindsTab")]
    public void EverySection_IsDrawnByItsSettingsView(string pane, string gate, params string[] views)
    {
        var element = Named(Overlay(), pane);
        Assert.Equal($"{{Binding Settings.Sections.{gate}}}", element.Attribute("IsVisible")?.Value);

        var settingsViews = element.Descendants()
            .Where(e => e.Name.NamespaceName == "using:DotCharter.UI.Views.Settings")
            .Select(e => $"{e.Name.LocalName}:{e.Attribute("DataContext")?.Value}")
            .ToList();
        Assert.Equal(
            views.Select(v => $"{v.Split(':')[0]}:{{Binding Settings.Sections.{v.Split(':')[1]}}}").ToList(),
            settingsViews);
    }

    /// <summary>The window's sections are exactly the pages the curated list
    /// names, one pane each, in the list's order.</summary>
    [Fact]
    public void EveryCuratedSection_HasAPane()
    {
        var pages = PlayModeSettingsSections.All.Select(s => s.PageKey).ToList();
        Assert.Equal(
            [SettingsPageKeys.Play, SettingsPageKeys.Display, SettingsPageKeys.Audio, SettingsPageKeys.Keybinds],
            pages);
        Assert.Equal(pages.Count, DotCharter.UI.Views.PlayMode.PlayModeView.GameplaySettingsPaneNames.Length);
    }

    /// <summary>
    ///     The window is ONE gated root with a gated pane per section inside it,
    ///     so <c>HiddenSubtreePrewarmer.HiddenChildrenOf</c> reaches the root
    ///     only; each pane would otherwise pay its whole first layout on the
    ///     user's first section switch. The list is looked up by <c>x:Name</c>,
    ///     so a rename in the markup is a silent no-op; this cross-checks both
    ///     directions.
    /// </summary>
    [Fact]
    public void EveryGatedPane_IsExposedForPrewarm()
    {
        var declared = DotCharter.UI.Views.PlayMode.PlayModeView.GameplaySettingsPaneNames;
        var inMarkup = Overlay().Descendants()
            .Select(e => e.Attributes().FirstOrDefault(a => a.Name.LocalName == "Name")?.Value)
            .Where(n => n != null && n.EndsWith("Pane", StringComparison.Ordinal))
            .Select(n => n!)
            .ToList();

        Assert.Equal(inMarkup.OrderBy(n => n, StringComparer.Ordinal).ToList(),
            declared.OrderBy(n => n, StringComparer.Ordinal).ToList());
    }

    /// <summary>A zero capture peak is SILENCE, not 0 dB. Getting that backwards
    /// lights every bar on the meter red for a dead input.</summary>
    [Fact]
    public void PeakToDb_MapsSilenceAndFullScale()
    {
        Assert.True(double.IsNegativeInfinity(PlayModeSettingsViewModel.PeakToDb(0f)));
        Assert.Equal(0.0, PlayModeSettingsViewModel.PeakToDb(1f), 6);
        Assert.Equal(-6.0206, PlayModeSettingsViewModel.PeakToDb(0.5f), 3);
        Assert.True(PlayModeSettingsViewModel.PeakToDb(0.0001f) < PlayModeSettingsViewModel.InputMeterFloorDb);
    }

    private static XElement Named(XElement root, string name)
    {
        var element = root.Descendants().SingleOrDefault(e =>
            e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == name));
        Assert.True(element != null, $"'{name}' is not in the settings window's markup");
        return element!;
    }

    private static XElement Overlay()
    {
        var root = PlayModeMarkup.Document().Descendants().SingleOrDefault(e =>
            e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == OverlayName));
        Assert.True(root != null,
            $"'{OverlayName}' is not in the Play Mode markup — a renamed root silently skips every guard here");
        return root!;
    }
}
