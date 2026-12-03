using DotCharter.Services.Editing.Tracks;
using DotCharter.UI.Editing.Showlights;
using DotCharter.UI.Editing.Tracks;
using DotCharter.UI.Input;

namespace DotCharter.Tests.UI;

/// <summary>
///     The timeline's SHOWLIGHTS row (#1065), the pure half: the row-menu rules it shares with the other
///     rows (auto-hide when empty, kept when switched on or by "Show all rows", compact rows, never on a
///     stacked track), its place and hit test in the ribbon, the block layout the drawing and the pointer
///     share, its labels and its right-click menu.
/// </summary>
public sealed class ShowlightRowTests
{
    private static readonly RibbonContent Empty = new(0, true, true, false);
    private static readonly RibbonContent WithShowlights = Empty with { HasShowlights = true };

    [Fact]
    public void TheRow_AutoHidesWhenEmpty_AndShowsWithCues()
    {
        var toggles = RibbonLanes.All | RibbonLanes.Showlights;
        Assert.Equal(0, (int)(RibbonLaneRules.Visible(toggles, true, Empty) & RibbonLanes.Showlights));
        Assert.Equal(RibbonLanes.Showlights, RibbonLaneRules.Visible(toggles, true, WithShowlights) & RibbonLanes.Showlights);
        Assert.Equal(RibbonLanes.Showlights, RibbonLaneRules.Visible(toggles, false, Empty) & RibbonLanes.Showlights);
        Assert.Equal(RibbonLaneHiddenReason.Empty,
            RibbonLaneRules.HiddenReason(RibbonLanes.Showlights, toggles, true, Empty));
        Assert.Equal(RibbonLaneHiddenReason.Off,
            RibbonLaneRules.HiddenReason(RibbonLanes.Showlights, RibbonLanes.All, true, WithShowlights));
    }

    [Fact]
    public void SwitchingItOn_OrShowAllRows_KeepsTheEmptyRow_AndAStackedTrackNeverHasIt()
    {
        var ribbon = new RibbonVisibility { ShowShowlights = false };
        Assert.False(RibbonLaneRules.Compose(ribbon, Empty).ShowShowlights);
        ribbon.ShowShowlights = true;
        Assert.True(RibbonLaneRules.Compose(ribbon, Empty).ShowShowlights);

        ribbon.ForceShowlights = false;
        Assert.False(RibbonLaneRules.Compose(ribbon, Empty).ShowShowlights);
        ribbon.ShowAllLanes();
        Assert.True(RibbonLaneRules.Compose(ribbon, Empty).ShowShowlights);

        Assert.False(RibbonLaneRules.Compose(ribbon, WithShowlights, isStacked: true).ShowShowlights);
    }

    [Fact]
    public void TheRow_SitsUnderLyrics_HitTests_AndGetsSmallerWithCompactRows()
    {
        var lanes = RibbonLanes.All | RibbonLanes.Showlights | RibbonLanes.Links;
        var layout = new RibbonLayout(lanes);
        Assert.Equal(layout.LyricY + layout.RowPitch, layout.ShowlightY);
        Assert.Equal(layout.ShowlightY + layout.RowPitch, layout.LinkY);
        Assert.Equal(EventRow.Showlight, layout.HitTestRow(layout.ShowlightY + 1));

        var compact = new RibbonLayout(lanes, RibbonDensity.Compact);
        Assert.True(compact.TotalHeight < layout.TotalHeight);
        Assert.Equal(EventRow.Showlight, compact.HitTestRow(compact.ShowlightY + 1));
        Assert.Equal(new RibbonLayout(RibbonLanes.All).TotalHeight + RibbonLayout.RowHeight,
            new RibbonLayout(RibbonLanes.All | RibbonLanes.Showlights).TotalHeight);
    }

    [Fact]
    public void Labels_UseThePalettesWords()
    {
        var labels = ShowlightRowLabels.Build(FakeLocalization.English());
        Assert.Equal("Fog: Green", labels.Full(24));
        Assert.Equal("Blue+", labels.Short(57));
        Assert.Equal("On", labels.Short(66));
        Assert.Contains('+', labels.AllText);
        Assert.Equal(labels.AllText.Length, labels.AllText.Distinct().Count());
    }

    [Fact]
    public void Layout_PutsOnePositionsCuesSideBySideInLaneOrder_AndShrinksLabelsToFit()
    {
        var beats = Enumerable.Range(0, 16).Select(i => new BeatMarker { Time = i * 500, Bpm = 120 }).ToList();
        var lights = new List<Showlight>
        {
            Cue(0, "LASERS_ON"), Cue(0, "FOG_GREEN"), Cue(0, "BEAMS_BLUE"), Cue(4, "FOG_RED")
        };
        var labels = ShowlightRowLabels.Build(FakeLocalization.English());
        static float Measure(string text) => text.Length * 6f;

        var layout = new ShowlightRowLayout();
        // 2000 ms between the positions: at 1 px/ms every long label fits.
        layout.Build(lights, beats, 1, 1.0, 19f, null, labels, Measure);
        Assert.Equal("Fog: Green", layout.Text(1));
        Assert.Equal(0f, layout.Offset(1));
        Assert.True(layout.Offset(2) > layout.Offset(1) && layout.Offset(0) > layout.Offset(2), "lane order is fog, beams, lasers");
        Assert.Same(lights[2], layout.HitTest(layout.Offset(2) + 1));
        Assert.Same(lights[3], layout.HitTest(2000 + 1));
        Assert.Null(layout.HitTest(1500));

        // 0.1 px/ms: 200 px of room, the long labels no longer fit, the short ones do.
        layout.Build(lights, beats, 1, 0.1, 19f, null, labels, Measure);
        Assert.Equal("Green", layout.Text(1));
        // 0.01 px/ms: 20 px, plain swatches.
        layout.Build(lights, beats, 1, 0.01, 19f, null, labels, Measure);
        Assert.Null(layout.Text(1));
        Assert.Equal(ShowlightRowLayout.SwatchWidth(19f), layout.Width(1));
        Assert.True(layout.IsCurrent(lights, 1, 0.01, 19f, null, labels));
        Assert.False(layout.IsCurrent(lights, 2, 0.01, 19f, null, labels));
    }

    [Fact]
    public void TheMenu_OffersTheCuesOfTheLane_AndAddsOnAnEmptySpot()
    {
        var loc = FakeLocalization.English();
        string? chosen = null;
        var deleted = false;
        var menu = ShowlightRowMenu.ForCue(Cue(0, "FOG_GREEN"), loc, t => chosen = t, () => deleted = true, () => { });
        var options = menu[0].Children!;
        Assert.Equal(12, options.Count);
        Assert.False(options[0].IsEnabled); // the current cue
        options[1].Invoke!();
        Assert.Equal("FOG_PINK", chosen);
        menu[^1].Invoke!();
        Assert.True(deleted);

        var empty = ShowlightRowMenu.ForEmpty(loc, t => chosen = t, () => { });
        Assert.Equal(["Showlight_Menu_AddFog", "Showlight_Menu_AddBeams", "Showlight_Menu_AddLasers"],
            empty.Take(3).Select(i => i.LocKey));
        empty[2].Children![0].Invoke!();
        Assert.Equal("LASERS_ON", chosen);
        Assert.Equal("On", empty[2].Children![0].LiteralHeader);
    }

    private static Showlight Cue(int beat, string type) =>
        DotCharter.Services.Editing.Showlights.ShowlightEdits.Create(new FractionalPosition(beat), type)!;
}
