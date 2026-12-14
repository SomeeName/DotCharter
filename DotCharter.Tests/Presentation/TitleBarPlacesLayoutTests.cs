using DotCharter.Presentation.Shared;

namespace DotCharter.Tests.Presentation;

public sealed class TitleBarPlacesLayoutTests
{
    private const double Divider = 12;

    [Fact]
    public void AWideBar_CentresThePlaces() =>
        Assert.Equal(TitleBarPlacesMode.Centred, TitleBarPlacesLayout.Decide(1920, 400, 1600, 360, 140, Divider));

    [Fact]
    public void WhenTheCentreWouldHitTheMenu_ThePlacesSitBesideIt() =>
        // Centred at (1100 - 360) / 2 = 370 would start under the 400 px menu.
        Assert.Equal(TitleBarPlacesMode.BesideMenu, TitleBarPlacesLayout.Decide(1100, 400, 850, 360, 140, Divider));

    [Fact]
    public void WhenTheCentreWouldHitTheRightCluster_ThePlacesSitBesideTheMenu() =>
        Assert.Equal(TitleBarPlacesMode.BesideMenu, TitleBarPlacesLayout.Decide(1400, 300, 880, 360, 140, Divider));

    [Fact]
    public void WhenEvenBesideTheMenuIsTooTight_ThePlacesDropTheirLabels() =>
        Assert.Equal(TitleBarPlacesMode.IconsOnly, TitleBarPlacesLayout.Decide(900, 400, 700, 360, 140, Divider));

    [Fact]
    public void WhenEvenTheIconsDoNotFit_GoToAnythingDropsItsWordsToo() =>
        Assert.Equal(TitleBarPlacesMode.IconsAndShortSearch, TitleBarPlacesLayout.Decide(1024, 585, 692, 292, 124, Divider));

    [Fact]
    public void TheGapIsKeptOnBothSides()
    {
        // Exactly the gap either side still centres; one pixel less does not.
        const double width = 1000, places = 200;
        var left = (width - places) / 2;
        Assert.Equal(TitleBarPlacesMode.Centred,
            TitleBarPlacesLayout.Decide(width, left - TitleBarPlacesLayout.Gap, left + places + TitleBarPlacesLayout.Gap, places, 100, Divider));
        Assert.NotEqual(TitleBarPlacesMode.Centred,
            TitleBarPlacesLayout.Decide(width, left - TitleBarPlacesLayout.Gap + 1, left + places + TitleBarPlacesLayout.Gap, places, 100, Divider));
    }
}
