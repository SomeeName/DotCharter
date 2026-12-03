using Avalonia;
using Avalonia.Input;
using DotCharter.Services.Editing.Showlights;
using DotCharter.UI.Controls.Layers;
using DotCharter.UI.Input.Tools.EventInteractionGestures;
using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.UI.Input.Tools;

/// <summary>
///     The pointer on the timeline's SHOWLIGHTS row, for <see cref="EventInteractionTool" />. It works
///     like the other marker rows: a click selects a cue (Ctrl or Shift adds to the selection, Ctrl on a
///     selected cue drops it), a drag moves the selection along the grid, a double-click opens the
///     Showlights editor on that cue, Shift+right-click deletes it, and a right-click opens the row's
///     menu (change the cue, delete it, or on an empty spot add one). Every edit is one undo step built
///     by <see cref="ShowlightEdits" />, the same actions the Showlights editor pushes.
///     The cue under the pointer comes from the block layout the row was drawn with, or, on a block
///     pinned at the left edge, from the rect the layer registered for it (<see cref="PinnedCueAt(PinnedLabelHitRegistry, ToolContext)" />).
/// </summary>
public sealed class ShowlightRowInteraction
{
    private readonly IHistoryService _historyManager;
    private readonly IAppLogger _logger;
    private readonly ILocalizationService _localization;
    private readonly Func<ToolContext, ShowlightRowHost> _host;

    public ShowlightRowInteraction(IHistoryService historyManager, IAppLogger logger, ILocalizationService localization,
        Func<ToolContext, ShowlightRowHost> host)
    {
        _historyManager = historyManager;
        _logger = logger;
        _localization = localization;
        _host = host;
        Gesture = new ShowlightDragGesture(historyManager, logger);
    }

    /// <summary>The row's drag, which the tool routes moves and the release to.</summary>
    public ShowlightDragGesture Gesture { get; }

    /// <summary>
    ///     The cue under the pointer at <paramref name="ms" />, or null. Only while the drawn layout still
    ///     matches the project's cues: after an undo or a project switch the old blocks hit nothing.
    /// </summary>
    public static Showlight? CueAt(ChartEditorViewModel editor, ChartProject? project, double ms)
    {
        var layout = editor.ShowlightRow.Layout;
        return project != null && layout.Holds(project.Showlights) ? layout.HitTest(ms) : null;
    }

    /// <summary>
    ///     The cue whose block is pinned at the left edge under <paramref name="position" />, or null. Like
    ///     <see cref="CueAt" />, only while the drawn layout still matches the project's cues: the rect was
    ///     registered last frame, so after a delete, an undo or a project switch it may name a cue that is gone.
    /// </summary>
    public static Showlight? PinnedCueAt(PinnedLabelHitRegistry registry, object viewport, Point position,
        ChartEditorViewModel editor, ChartProject? project) =>
        project != null && editor.ShowlightRow.Layout.Holds(project.Showlights) &&
        registry.TryHit(viewport, position, out var hit) && hit.Kind == PinnedLabelHitRegistry.PinnedLabelKind.Showlight
            ? hit.Showlight
            : null;

    /// <summary><see cref="PinnedCueAt(PinnedLabelHitRegistry, object, Point, ChartEditorViewModel, ChartProject?)" />
    /// for the pointer in <paramref name="context" />.</summary>
    public static Showlight? PinnedCueAt(PinnedLabelHitRegistry registry, ToolContext context) =>
        PinnedCueAt(registry, context.Viewport, context.Position, context.ViewModel.ChartEditor,
            context.ViewModel.ProjectState.ActiveProject);

    /// <summary>Hover: the cue under the pointer gets the ring; <paramref name="pinned" /> is the cue of a
    /// pinned block under it, which wins over the time lookup.</summary>
    public static void Hover(ToolContext context, bool onRow, Showlight? pinned = null)
    {
        var vm = context.ViewModel;
        vm.ChartEditor.Selection.HoveredShowlight =
            pinned ?? (onRow ? CueAt(vm.ChartEditor, vm.ProjectState.ActiveProject, context.ExactTimeMs) : null);
    }

    /// <summary>A press on the row; <paramref name="pinned" /> is the cue of a pinned block under the pointer.</summary>
    public void Press(PointerPressedEventArgs e, ToolContext context, Showlight? pinned = null)
    {
        var host = _host(context);
        if (host.Project is not { } project) return;
        var cue = pinned ?? CueAt(host.Editor, project, context.ExactTimeMs);
        if (context.Properties.IsRightButtonPressed)
        {
            RightPress(context, host, project, cue);
            return;
        }

        if (!context.Properties.IsLeftButtonPressed) return;
        var selected = host.Editor.Selection.SelectedShowlights;
        if (cue == null)
        {
            selected.Clear();
            return;
        }

        if (e.ClickCount == 2)
        {
            Gesture.Cancel(context);
            OpenEditorAt(host, cue);
            return;
        }

        var additive = context.Modifiers.HasFlag(KeyModifiers.Control) || context.Modifiers.HasFlag(KeyModifiers.Shift);
        if (context.Modifiers.HasFlag(KeyModifiers.Control) && selected.Contains(cue))
        {
            selected.Remove(cue);
            return;
        }

        Select(context, host.Editor, cue, additive);
        _logger.Info(AppLogCategory.Events,
            $"Selected showlight {cue.Type} at {cue.Position}. Selected={selected.Count}.");
        Gesture.Start(context.Track, host.Editor.ShowlightRow, project.Showlights, selected.ToList(), cue,
            context.ExactTimeMs, context.Position);
    }

    private void RightPress(ToolContext context, ShowlightRowHost host, ChartProject project, Showlight? cue)
    {
        var selected = host.Editor.Selection.SelectedShowlights;
        var redraw = host.Editor.RequestRedraw;
        if (cue == null)
        {
            var at = host.Editor.SnapToGrid(context.ExactTimeMs);
            context.Viewport.ShowContextMenu(ShowlightRowMenu.ForEmpty(_localization,
                type => Do(ShowlightEdits.Add(project, at, type, redraw), $"Added showlight {type} at {at}."),
                () => OpenEditorAt(host, null)));
            return;
        }

        if (context.Modifiers.HasFlag(KeyModifiers.Shift))
        {
            Do(ShowlightEdits.Remove(project, [cue], selected, redraw), $"Deleted showlight {cue.Type} at {cue.Position}.");
            return;
        }

        if (!selected.Contains(cue)) Select(context, host.Editor, cue, additive: false);
        context.Viewport.ShowContextMenu(ShowlightRowMenu.ForCue(cue, _localization,
            type => Do(ShowlightEdits.SetType(project, selected.ToList(), type, redraw), $"Changed showlights to {type}."),
            () => Do(ShowlightEdits.Remove(project, selected.ToList(), selected, redraw), "Deleted selected showlights."),
            () => OpenEditorAt(host, cue)));
    }

    /// <summary>Picks <paramref name="cue" />: alone (the rest of the selection dropped, like a click on any
    /// other row), or added to the showlights already picked.</summary>
    private static void Select(ToolContext context, ChartEditorViewModel editor, Showlight cue, bool additive)
    {
        var selection = editor.Selection;
        if (!additive && !selection.SelectedShowlights.Contains(cue))
        {
            selection.ClearSelections();
            if (!ReferenceEquals(context.Track.Selection, selection)) context.Track.Selection.ClearSelections();
        }

        if (!selection.SelectedShowlights.Contains(cue)) selection.SelectedShowlights.Add(cue);
    }

    /// <summary>
    ///     Opens the Showlights editor. On a cue it moves the playhead there and opens on the cue's
    ///     EXACT position, not the playhead snapped to the grid: an imported cue off the grid would
    ///     otherwise open on an empty grid line, and saving would add a second cue next to it.
    /// </summary>
    private void OpenEditorAt(ShowlightRowHost host, Showlight? cue)
    {
        if (cue != null) host.Editor.ExecuteSeek(cue.GetTimeMs(host.Editor.Beats));
        var where = cue == null ? "the playhead" : cue.Position.ToString();
        _logger.Info(AppLogCategory.Events, $"Opening the Showlights editor from the timeline row at {where}.");
        host.OpenEditor(cue?.Position);
    }

    /// <summary>The app's host: the window's project, editor and Showlights dialog.</summary>
    public static ShowlightRowHost FromWindow(ToolContext context)
    {
        var vm = context.ViewModel;
        return new ShowlightRowHost(vm.ProjectState.ActiveProject, vm.ChartEditor, vm.ShellDialogs.OpenShowlightsAt);
    }

    private void Do(IChartAction? action, string log)
    {
        if (action != null && _historyManager.Do(action)) _logger.Info(AppLogCategory.Events, log);
    }
}
