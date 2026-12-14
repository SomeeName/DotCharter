using DotCharter.UI.Constants;
using DotCharter.UI.Layout;
using DotCharter.UI.ViewModels.Shell;

namespace DotCharter.Tests.UI.ViewModels.Shell;

/// <summary>
///     The side Inspector's rules: where it sits, the pin, and when the unpinned overlay slides
///     in and out. Pure: the config is a plain object and saves are counted.
/// </summary>
public sealed class SideInspectorViewModelTests
{
    private readonly AppConfig _config = new();
    private int _saves;

    private SideInspectorViewModel Side(bool atSide = true, bool pinned = false)
    {
        _config.InspectorAtSide = atSide;
        _config.SideInspectorPinned = pinned;
        return new SideInspectorViewModel(() => _config, () => _saves++);
    }

    [Fact]
    public void TheBottomDockIsTheDefault()
    {
        var config = new AppConfig();
        var side = new SideInspectorViewModel(() => config, () => { });

        Assert.True(side.IsAtBottom);
        Assert.False(side.IsDocked);
        Assert.False(side.IsOverlay);
        Assert.True(side.IsPinned);
        Assert.Equal(SideInspectorViewModel.DefaultWidthPx, side.WidthPx);
    }

    [Fact]
    public void ThePlacementAndThePinArePersisted()
    {
        var side = Side(atSide: false, pinned: true);

        side.ShowAtSideCommand.Execute(null);
        side.TogglePinCommand.Execute(null);

        Assert.True(_config.InspectorAtSide);
        Assert.False(_config.SideInspectorPinned);
        Assert.Equal(2, _saves);
        side.ShowAtBottomCommand.Execute(null);
        Assert.False(_config.InspectorAtSide);
    }

    [Fact]
    public void Pinned_IsDockedAndASelectionChangesNothing()
    {
        var side = Side(pinned: true);

        side.OnSelectionChanged(hasSoundSelection: true, focusInside: false);

        Assert.True(side.IsDocked);
        Assert.False(side.IsOverlayOpen);
        Assert.False(side.RequestSlideOut(focusInside: false));
        Assert.True(side.IsDocked);
    }

    [Fact]
    public void Unpinned_SelectingASoundSlidesItIn_ClearingSlidesItOut()
    {
        var side = Side();
        Assert.True(side.IsOverlay);
        Assert.False(side.IsOverlayOpen);

        side.OnSelectionChanged(hasSoundSelection: true, focusInside: false);
        Assert.True(side.IsOverlayOpen);

        side.OnSelectionChanged(hasSoundSelection: false, focusInside: false);
        Assert.False(side.IsOverlayOpen);
    }

    [Fact]
    public void EscOrAnEmptyClick_SlidesItOut()
    {
        var side = Side();
        side.OnSelectionChanged(true, false);

        Assert.True(side.RequestSlideOut(focusInside: false));
        Assert.False(side.IsOverlayOpen);
        Assert.False(side.RequestSlideOut(focusInside: false));
    }

    [Fact]
    public void ItNeverSlidesOutWhileFocusIsInside()
    {
        var side = Side();
        side.OnSelectionChanged(true, false);

        Assert.False(side.RequestSlideOut(focusInside: true));
        side.OnSelectionChanged(hasSoundSelection: false, focusInside: true);

        Assert.True(side.IsOverlayOpen);
    }

    [Fact]
    public void Unpinning_HidesThePanel_PinningDocksIt()
    {
        var side = Side(pinned: true);

        side.TogglePinCommand.Execute(null);
        Assert.True(side.IsOverlay);
        Assert.False(side.IsOverlayOpen);

        side.OnSelectionChanged(true, false);
        side.TogglePinCommand.Execute(null);
        Assert.True(side.IsDocked);
        Assert.False(side.IsOverlayOpen);
    }

    [Fact]
    public void AtTheBottom_TheOverlayNeverOpens()
    {
        var side = Side(atSide: false);

        side.OnSelectionChanged(true, false);

        Assert.False(side.IsOverlayOpen);
        Assert.False(side.IsDocked);
    }

    [Fact]
    public void AHiddenInspector_FloatingClosedOrInARun_NeitherDocksNorOpens()
    {
        var side = Side(pinned: true);

        side.SetHostShown(false);
        Assert.False(side.IsDocked);
        side.TogglePinCommand.Execute(null);
        side.OnSelectionChanged(true, false);
        Assert.False(side.IsOverlayOpen);

        side.SetHostShown(true);
        side.OnSelectionChanged(true, false);
        Assert.True(side.IsOverlayOpen);
        side.SetHostShown(false);
        Assert.False(side.IsOverlayOpen);
    }

    [Fact]
    public void ADraggedWidthIsRemembered_NeverUnderTheFloor()
    {
        var side = Side();

        side.RememberWidth(512.4);
        Assert.Equal(512, _config.SideInspectorWidth);
        Assert.Equal(512, side.WidthPx);

        side.RememberWidth(100);
        Assert.Equal(SideInspectorViewModel.MinWidthPx, side.WidthPx);
        side.RememberWidth(double.NaN);
        Assert.Equal(SideInspectorViewModel.MinWidthPx, _config.SideInspectorWidth);
    }

    [Fact]
    public void Reveal_LeavesANoteClearOfThePanelAlone()
    {
        var anchor = 10_000.0;
        var noteMs = anchor + 100;

        Assert.Null(SideInspectorReveal.AnchorKeepingVisible(noteMs, anchor, 0.5, 1200));
    }

    [Fact]
    public void Reveal_PansANoteUnderThePanelToItsLeft()
    {
        const double anchor = 10_000.0;
        const double ppm = 0.5;
        const double panelLeft = 800;
        var noteMs = anchor + (1000 - ChartEditorConstants.PlayheadX) / ppm;

        var next = SideInspectorReveal.AnchorKeepingVisible(noteMs, anchor, ppm, panelLeft);

        Assert.NotNull(next);
        var noteX = ChartEditorConstants.PlayheadX + (noteMs - next!.Value) * ppm;
        Assert.Equal(panelLeft - SideInspectorReveal.MarginPx, noteX, 3);
    }
}
