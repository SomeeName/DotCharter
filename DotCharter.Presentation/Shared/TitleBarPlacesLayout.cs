namespace DotCharter.Presentation.Shared;

public enum TitleBarPlacesMode
{
    Centred,
    BesideMenu,
    IconsOnly,
    IconsAndShortSearch
}

/// <summary>
///     Where the title bar's place switcher (Home, Library, Chart, Rig) goes: centred in the bar
///     when it clears the menu and the right-hand cluster, else right after the menu behind a
///     divider, icons only when even that is too tight, and last "Go to anything" drops its
///     words too. <c>clusterLeft</c> is where the right-hand cluster starts with those words.
/// </summary>
public static class TitleBarPlacesLayout
{
    public const double Gap = 12;

    public static TitleBarPlacesMode Decide(double barWidth, double menuRight, double clusterLeft,
        double labelledWidth, double iconsWidth, double dividerWidth)
    {
        var left = (barWidth - labelledWidth) / 2;
        if (left >= menuRight + Gap && left + labelledWidth <= clusterLeft - Gap)
            return TitleBarPlacesMode.Centred;

        if (menuRight + dividerWidth + labelledWidth <= clusterLeft - Gap)
            return TitleBarPlacesMode.BesideMenu;

        return menuRight + dividerWidth + iconsWidth <= clusterLeft - Gap
            ? TitleBarPlacesMode.IconsOnly
            : TitleBarPlacesMode.IconsAndShortSearch;
    }
}
