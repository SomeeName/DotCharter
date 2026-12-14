using Avalonia;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.Controls;
using DotCharter.UI.Controls.InspectorV3;

namespace DotCharter.Tests.UI;

/// <summary>
///     The upright Inspector board: strings are columns, lowest on the left, frets go down from the nut, so a click
///     picks the string under it and the fret row it falls in; the lying board keeps its rows. And the pinned split
///     never hands its first child more than its share.
/// </summary>
public sealed class InspectorBoardUprightTests
{
    private const double Gutter = 46;
    private static readonly Size Upright = new(Gutter + 6 * 40 + 6, 26 + 5 * 30);

    private static InspectorBoardState State(int firstFret = 1) =>
        new(["E", "A", "D", "G", "B", "E"], StringColorLayout.Standard(6)) { Frets = [null, 0, 2, 2, 1, 0], FirstFret = firstFret };

    [Theory]
    [InlineData(Gutter + 20, 20 + 15, 0, 1)]
    [InlineData(Gutter + 5 * 40 + 20, 20 + 45, 5, 2)]
    [InlineData(Gutter + 2 * 40 + 20, 10, 2, 0)]
    [InlineData(Gutter + 3 * 40 + 1, 20 + 4 * 30 + 29, 3, 5)]
    public void AnUprightClick_PicksTheColumnsString_AndTheFretRowItFallsIn(double x, double y, int stringIndex, int fret)
    {
        var pick = InspectorV3BoardGeometry.PickUpright(State(), Upright, 0, 5, Gutter, new Point(x, y), edit: true);
        Assert.Equal(new InspectorBoardPick(stringIndex, fret, true), pick);
    }

    [Fact]
    public void AnUprightClick_InTheFretNumberBand_PicksNothing() =>
        Assert.Null(InspectorV3BoardGeometry.PickUpright(State(), Upright, 0, 5, Gutter, new Point(10, 60), edit: false));

    [Fact]
    public void TheUprightWindow_StartsAtTheShape_AndKeepsItsHighestFret() =>
        Assert.Equal(7, InspectorBoardWindow.First(State(7) with { Dots = [new InspectorBoardDot(2, 9, "3", 0, false, false)] }, 5, 0));

    [Fact]
    public void ALyingClick_StillPicksByRow_LowestStringOnTop()
    {
        var pick = InspectorV3BoardGeometry.PickAt(State(), new Size(320, 6 * 22 + 20), 0, new Point(44 + 5, 5), edit: false);
        Assert.Equal(new InspectorBoardPick(0, 1, false), pick);
    }

    [Theory]
    [InlineData(300, 1000, 0.6, 300)]
    [InlineData(900, 1000, 0.6, 600)]
    [InlineData(900, double.PositiveInfinity, 0.6, 900)]
    public void ThePinnedPart_GetsWhatItAsks_UpToItsShare(double wanted, double height, double share, double expected) =>
        Assert.Equal(expected, PinnedSplitPanel.PinHeight(wanted, height, share));
}
