using Avalonia;
using Avalonia.Input;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Rendering.Timeline2D;
using DotCharter.Services.Editing.Showlights;
using DotCharter.Services.Editing.Tracks;
using DotCharter.Tests.Presentation.Dialogs;
using DotCharter.UI.Constants;
using DotCharter.UI.Controls;
using DotCharter.UI.Controls.Layers;
using DotCharter.UI.Editing.Showlights;
using DotCharter.UI.Editing.Tracks;
using DotCharter.UI.Input;
using DotCharter.UI.Input.Tools;

namespace DotCharter.Tests.UI.Input.Tools;

/// <summary>
///     The pointer on the SHOWLIGHTS row, without a GPU: a click selects, a right-click opens the cue's
///     menu (or "add" on an empty spot), Shift+right-click deletes, a double-click opens the Showlights
///     editor on the cue's exact position. The old blocks never answer after an undo or a project switch.
///     A cue that started before the left edge keeps its block pinned there in full, and that block
///     answers the pointer for its cue (#1078).
/// </summary>
public sealed class ShowlightRowInteractionTests
{
    private readonly ChartEditHarness _h = new();
    private readonly MenuViewport _viewport = new();
    private readonly List<FractionalPosition?> _opened = [];
    private readonly ShowlightRowInteraction _row;
    private readonly ToolContext _context;

    public ShowlightRowInteractionTests()
    {
        _row = new ShowlightRowInteraction(_h.History, new FakeAppLogger(), FakeLocalization.KeysOnly(),
            _ => new ShowlightRowHost(_h.State.ActiveProject, _h.Editor, _opened.Add));
        _context = new ToolContext(null!, _viewport, _h.Editor.TrackContexts)
        {
            Track = _h.Editor.TrackContexts.GetOrCreate(_h.State.ActiveArrangement!)
        };
    }

    [Fact]
    public void Press_RightClick_ShiftRightClick_AndDoubleClick_RouteToTheirActions()
    {
        var cue = AddCue(new FractionalPosition(2), "FOG_GREEN");
        Draw();
        var cueMs = cue.GetTimeMs(_h.Editor.Beats) + 1;

        Press(cueMs, right: false);
        Assert.Equal([cue], _h.Editor.Selection.SelectedShowlights);

        Press(cueMs, right: true);
        Assert.Contains(_viewport.LastMenu!, i => i.LocKey == "Showlight_Menu_Change");

        Press(cueMs, right: false, clicks: 2);
        Assert.Equal([cue.Position], _opened);

        Press(cueMs, right: true, modifiers: KeyModifiers.Shift);
        Assert.Empty(_h.Project.Showlights);
    }

    [Fact]
    public void AfterUndoingTheOnlyCue_TheSpotIsEmpty_AndRightClickOffersAdd()
    {
        var cue = AddCue(new FractionalPosition(2), "FOG_GREEN");
        Draw();
        var cueMs = cue.GetTimeMs(_h.Editor.Beats) + 1;
        _h.History.Undo();

        Assert.Null(ShowlightRowInteraction.CueAt(_h.Editor, _h.Project, cueMs));
        Press(cueMs, right: true);
        Assert.Equal("Showlight_Menu_AddFog", _viewport.LastMenu![0].LocKey);
    }

    [Fact]
    public void AfterSwitchingToAProjectWithoutCues_TheOldBlocksHitNothing()
    {
        var cue = AddCue(new FractionalPosition(2), "FOG_GREEN");
        Draw();
        var cueMs = cue.GetTimeMs(_h.Editor.Beats) + 1;

        var other = new ChartProject();
        Assert.Null(ShowlightRowInteraction.CueAt(_h.Editor, other, cueMs));

        // The row draws nothing for an empty list and forgets its blocks.
        _h.Editor.ShowlightRow.Layout.Reset();
        Assert.Equal(0, _h.Editor.ShowlightRow.Layout.Count);
        Assert.Null(_h.Editor.ShowlightRow.Layout.HitTest(cueMs));
    }

    [Fact]
    public void TheEditor_OpensOnAnOffGridCue_AndSavingWithoutChangesAddsNoSecondCue()
    {
        // 2 1/7 beats: not on any grid line the playhead snaps to.
        var offGrid = new FractionalPosition(2, new Fraction(1, 7));
        AddCue(offGrid, "FOG_GREEN");
        _h.State.CurrentTimeMs = offGrid.GetPositionMs(_h.Editor.Beats);
        Assert.NotEqual(offGrid, _h.Editor.SnapToGrid(_h.State.CurrentTimeMs));

        var vm = new ShowlightsViewModel(_h.Services);
        vm.StartAt(offGrid);

        Assert.Equal(offGrid.ToString(), vm.TargetPositionText);
        Assert.True(vm.HasShowlightsAtTarget);
        vm.SaveCommand.Execute(null);
        Assert.Single(_h.Project.Showlights);
    }

    [Fact]
    public void ScrolledPastACue_ItsBlockIsPinnedAtTheLeftEdgeInFull_AndRegisteredForThatCue()
    {
        var cue = AddCue(new FractionalPosition(2), "FOG_GREEN");
        AddCue(new FractionalPosition(8), "BEAMS_BLUE");
        var (batcher, registry, owner, rc) = RenderScrolledPast(cue);
        var fixedX = ChartEditorConstants.RenderMetrics.ActiveLabelFixedX;
        var layout = _h.Editor.ShowlightRow.Layout;
        var mid = rc.Ribbon.BarTop(rc.Ribbon.ShowlightY) + rc.Ribbon.Bar * 0.5f;

        // Unpinned, the block would start 10 px off-screen left and show only its last 2 px.
        var (left, right) = PaintedSpan(batcher, ShowlightLayer.Fill(cue));
        Assert.InRange(left, fixedX - 1.5f, fixedX + 0.5f);
        Assert.InRange(right - left, layout.Width(0) - 1f, layout.Width(0) + 3f);

        Assert.True(registry.TryHit(owner, new Point(fixedX + 1, mid), out var hit));
        Assert.Same(cue, hit.Showlight);
        Assert.Equal(PinnedLabelHitRegistry.PinnedLabelKind.Showlight, hit.Kind);
        Assert.Equal(new Rect(fixedX, rc.Ribbon.BarTop(rc.Ribbon.ShowlightY), layout.Width(0), rc.Ribbon.Bar), hit.Rect);
    }

    [Fact]
    public void ClickAndDoubleClickOnThePinnedBlock_ActOnItsCue_NotOnTheEventDialog()
    {
        var cue = AddCue(new FractionalPosition(2), "FOG_GREEN");
        AddCue(new FractionalPosition(8), "BEAMS_BLUE");
        var (_, registry, owner, rc) = RenderScrolledPast(cue);
        var onPin = new Point(ChartEditorConstants.RenderMetrics.ActiveLabelFixedX + 8,
            rc.Ribbon.BarTop(rc.Ribbon.ShowlightY) + rc.Ribbon.Bar * 0.5f);
        var pinned = ShowlightRowInteraction.PinnedCueAt(registry, owner, onPin, _h.Editor, _h.Project);
        Assert.Same(cue, pinned);
        // The time under the pinned block is past the cue's own block: the time lookup alone misses it.
        var msThere = rc.ViewStartMs + onPin.X / rc.CurrentZoom;
        Assert.Null(ShowlightRowInteraction.CueAt(_h.Editor, _h.Project, msThere));

        Press(msThere, right: false, pinned: pinned);
        Assert.Equal([cue], _h.Editor.Selection.SelectedShowlights);
        Press(msThere, right: false, clicks: 2, pinned: pinned);
        Assert.Equal([cue.Position], _opened);

        Assert.False(EventInteractionTool.TryOpenPinnedBadge(registry, owner, onPin, leftPressed: true, null,
            (_, _) => Assert.Fail("a showlight block must not open the event dialog")));
        var tool = UiSourceTree.ReadAllText(UiSourceTree.Resolve(Path.Combine(TestPaths.RepoRoot(), "DotCharter.UI",
            "Input", "Tools", "EventInteractionTool.cs")));
        Assert.Equal(2, tool.Split("PinnedCueAt(_pinnedRegistry, context)").Length - 1);
    }

    [Fact]
    public void PinnedBlock_AfterItsCueIsDeleted_HitsNothingUntilTheRowIsDrawnAgain()
    {
        var cue = AddCue(new FractionalPosition(2), "FOG_GREEN");
        AddCue(new FractionalPosition(8), "BEAMS_BLUE");
        var (_, registry, owner, rc) = RenderScrolledPast(cue);
        var onPin = new Point(ChartEditorConstants.RenderMetrics.ActiveLabelFixedX + 8,
            rc.Ribbon.BarTop(rc.Ribbon.ShowlightY) + rc.Ribbon.Bar * 0.5f);
        Assert.Same(cue, ShowlightRowInteraction.PinnedCueAt(registry, owner, onPin, _h.Editor, _h.Project));

        // The rect from the last frame still names the cue, but the cue is gone from the project.
        Assert.True(_h.History.Do(ShowlightEdits.Remove(_h.Project, [cue], _h.Editor.Selection.SelectedShowlights, null)!));
        Assert.Null(ShowlightRowInteraction.PinnedCueAt(registry, owner, onPin, _h.Editor, _h.Project));
        Assert.Null(ShowlightRowInteraction.PinnedCueAt(registry, owner, onPin, _h.Editor, null));
    }

    /// <summary>The row drawn with the view starting 50 ms (10 px) after <paramref name="cue" />.</summary>
    private (TimelineBatcher, PinnedLabelHitRegistry, object, ChartRenderContext) RenderScrolledPast(Showlight cue)
    {
        var registry = new PinnedLabelHitRegistry();
        var owner = new object();
        var start = cue.GetTimeMs(_h.Editor.Beats) + 50;
        var rc = new ChartRenderContext
        {
            Width = 1200,
            Height = 400,
            CurrentZoom = 0.2,
            ViewStartMs = start,
            ViewEndMs = start + 6000,
            Editor = _h.Editor,
            Project = _h.Project,
            Ribbon = RibbonLaneRules.Compose(new RibbonVisibility { ShowShowlights = true },
                new RibbonContent(0, false, false, false, HasShowlights: true))
        };
        var batcher = new TimelineBatcher();
        new ShowlightLayer(registry, owner).Render(batcher, rc);
        batcher.FinalizeFrame();
        return (batcher, registry, owner, rc);
    }

    /// <summary>Leftmost and rightmost x of every solid vertex painted in <paramref name="fill" />'s colour.</summary>
    private static (float Left, float Right) PaintedSpan(TimelineBatcher batcher, Avalonia.Media.Color fill)
    {
        var (left, right) = (float.PositiveInfinity, float.NegativeInfinity);
        for (var v = 0; v < batcher.SolidVertexCount; v++)
        {
            var o = v * 6;
            if (Math.Abs(batcher.SolidBuffer[o + 2] - fill.R / 255f) > 0.004f ||
                Math.Abs(batcher.SolidBuffer[o + 3] - fill.G / 255f) > 0.004f ||
                Math.Abs(batcher.SolidBuffer[o + 4] - fill.B / 255f) > 0.004f)
            {
                continue;
            }

            left = Math.Min(left, batcher.SolidBuffer[o]);
            right = Math.Max(right, batcher.SolidBuffer[o]);
        }

        return (left, right);
    }

    private Showlight AddCue(FractionalPosition at, string type)
    {
        Assert.True(_h.History.Do(ShowlightEdits.Add(_h.Project, at, type, null)!));
        return _h.Project.Showlights.Single(s => s.Position == at);
    }

    /// <summary>What the row's layer does each frame: lays out the blocks the pointer hit-tests.</summary>
    private void Draw() => _h.Editor.ShowlightRow.Layout.Build(_h.Project.Showlights, _h.Editor.Beats,
        _h.Editor.HistoryRevision, 0.2, 19f, null, ShowlightRowLabels.Build(FakeLocalization.English()), t => t.Length * 6f);

    private void Press(double ms, bool right, int clicks = 1, KeyModifiers modifiers = KeyModifiers.None,
        Showlight? pinned = null)
    {
        _context.ExactTimeMs = ms;
        _context.Modifiers = modifiers;
        _context.Position = new Point(ms * 0.2, 10);
        _context.Properties = new PointerPointProperties(right ? RawInputModifiers.RightMouseButton : RawInputModifiers.LeftMouseButton,
            right ? PointerUpdateKind.RightButtonPressed : PointerUpdateKind.LeftButtonPressed);
        _context.ResetSnapCache();
        var e = new PointerPressedEventArgs(_viewport, new Pointer(1, PointerType.Mouse, true), null!,
            _context.Position, 0, _context.Properties, modifiers, clicks);
        _row.Press(e, _context, pinned);
    }

    private sealed class MenuViewport : IChartViewport
    {
        public IReadOnlyList<TimelineMenuItem>? LastMenu { get; private set; }
        public double ViewportWidth => 2400;
        public double ViewportHeight => 400;
        public double TopMargin => 40;
        public double BottomMargin => 40;
        public bool LeftyFlip => false;
        public bool InvertStrings => false;
        public RibbonLayout TopRibbon => default;
        public float? MeasureTimelineLabelWidth(string text) => null;
        public void RequestNextFrameRendering() { }
        public void SetMarquee(Rect? marquee) { }
        public void ShowContextMenu(IReadOnlyList<TimelineMenuItem> items) => LastMenu = items;
    }
}
