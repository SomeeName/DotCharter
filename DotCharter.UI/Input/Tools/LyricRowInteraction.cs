using Avalonia.Input;
using DotCharter.UI.Input.Tools.EventInteractionGestures;

namespace DotCharter.UI.Input.Tools;

/// <summary>
///     The pointer on the timeline's lyric row, for <see cref="EventInteractionTool" />.
///     <list type="bullet">
///         <item>A click selects a syllable alone and a drag moves it (<see cref="LyricDragGesture" />).</item>
///         <item>Ctrl+click adds a syllable to the selection or takes it out; Shift+click selects every
///         syllable from the last click to this one, across lines; Ctrl+Shift+click selects the whole line.</item>
///         <item>A drag from an empty spot draws a box and selects what it touches (Shift or Ctrl adds);
///         a click on an empty spot inside a line selects that line, elsewhere it clears.</item>
///         <item>Dragging a syllable of a multi-selection moves the whole selection together
///         (<see cref="LyricGroupDragGesture" />); a click on it without dragging selects it alone.</item>
///         <item>A double-click renames, a right-click on a syllable deletes it and on an empty spot places one.</item>
///     </list>
/// </summary>
public sealed class LyricRowInteraction
{
    private readonly IHistoryService _historyManager;
    private readonly IAppLogger _logger;

    public LyricRowInteraction(IHistoryService historyManager, IConfigurationService configService, IAppLogger logger)
    {
        _historyManager = historyManager;
        _logger = logger;
        Drag = new LyricDragGesture(historyManager, configService, logger);
        GroupDrag = new LyricGroupDragGesture(historyManager, configService, logger);
        Marquee = new LyricMarqueeGesture(logger);
    }

    public LyricDragGesture Drag { get; }
    public LyricGroupDragGesture GroupDrag { get; }
    public LyricMarqueeGesture Marquee { get; }

    /// <summary>The row's gesture in progress, or null.</summary>
    public IEventGesture? Active =>
        Drag.IsActive ? Drag : GroupDrag.IsActive ? GroupDrag : Marquee.IsActive ? Marquee : null;

    /// <summary>The track the row's gesture in progress was started on, or null.</summary>
    public TrackEditorContext? ActiveTrack => Drag.Track ?? GroupDrag.Track ?? Marquee.Track;

    public void Press(PointerPressedEventArgs e, ToolContext context)
    {
        var vm = context.ViewModel;
        var selection = vm.ChartEditor.Selection;
        var phrases = vm.ChartEditor.ActiveVocalTrack?.Phrases;
        var (lyric, phrase) = EventInteractionHitTester.HitTestLyric(
            phrases, vm.ChartEditor.Beats, context.ExactTimeMs, vm.ProjectState.PixelsPerMs);

        if (context.Properties.IsRightButtonPressed)
        {
            if (lyric == null && !context.Modifiers.HasFlag(KeyModifiers.Shift))
            {
                if (vm.ShellDialogs.InlineEdit.Hosts(context.Viewport))
                    vm.ShellDialogs.InlineEdit.ShowLyric(context.ExactTimeMs, lyric);
            }
            else if (lyric != null && phrase != null && phrases != null)
            {
                _logger.Info(AppLogCategory.Events,
                    $"Right-click delete lyric '{lyric.Text}' at {lyric.Position.GetPositionMs(context.Track.Beats):0.###}ms.");
                _historyManager.Do(new RemoveLyricAction(phrases, phrase, lyric));
                if (selection.SelectedLyrics.Contains(lyric)) selection.SelectedLyrics.Remove(lyric);
            }
            return;
        }

        if (!context.Properties.IsLeftButtonPressed) return;
        var additive = context.Modifiers.HasFlag(KeyModifiers.Shift) || context.Modifiers.HasFlag(KeyModifiers.Control);

        if (lyric == null)
        {
            if (phrases == null)
            {
                selection.SelectedLyric = null;
                return;
            }

            Marquee.Start(context.Track, phrases,
                additive ? selection.SelectedLyrics : [], context.ExactTimeMs, context.Position);
            return;
        }

        // A modifier click never renames, however quickly it follows the last one.
        if (phrases != null)
        {
            // Ctrl+Shift+click takes the whole line (Alt+drag already pans the timeline).
            if (context.Modifiers.HasFlag(KeyModifiers.Control) && context.Modifiers.HasFlag(KeyModifiers.Shift) && phrase != null)
            {
                LyricRowSelection.SelectPhrase(selection, context.Track.Selection, phrase, additive: false);
                _logger.Info(AppLogCategory.Events,
                    $"Ctrl+Shift-click selected the lyric line of '{lyric.Text}'; {selection.SelectedLyrics.Count} syllables.");
                return;
            }

            if (context.Modifiers.HasFlag(KeyModifiers.Control))
            {
                LyricRowSelection.Toggle(selection, context.Track.Selection, lyric);
                _logger.Info(AppLogCategory.Events,
                    $"Ctrl-click lyric '{lyric.Text}'; {selection.SelectedLyrics.Count} selected.");
                return;
            }

            if (context.Modifiers.HasFlag(KeyModifiers.Shift))
            {
                LyricRowSelection.SelectRange(selection, context.Track.Selection, phrases, lyric);
                _logger.Info(AppLogCategory.Events,
                    $"Shift-click lyric '{lyric.Text}'; {selection.SelectedLyrics.Count} selected.");
                return;
            }

            if (e.ClickCount != 2 && selection.SelectedLyrics.Count > 1 && selection.SelectedLyrics.Contains(lyric))
            {
                LyricRowSelection.Replace(selection, context.Track.Selection, selection.SelectedLyrics.ToList(), lyric);
                GroupDrag.Start(context.Track, phrases, lyric, selection.SelectedLyrics, context.ExactTimeMs,
                    context.Position);
                return;
            }
        }

        EventInteractionTool.SelectLyricAlone(selection, context.Track.Selection, lyric);
        if (e.ClickCount == 2 && vm.ShellDialogs.InlineEdit.Hosts(context.Viewport))
        {
            Drag.Cancel(context);
            vm.ShellDialogs.InlineEdit.ShowLyric(context.ExactTimeMs, lyric);
            return;
        }
        _logger.Info(AppLogCategory.Events,
            $"Selected lyric '{lyric.Text}' at {lyric.Position.GetPositionMs(context.Track.Beats):0.###}ms.");

        Drag.Start(context.Track, lyric, context.ExactTimeMs, context.Position);
    }

    /// <summary>
    ///     The release of a press that started one of the row's gestures. A drag commits; a click without
    ///     a drag on a multi-selection's syllable selects it alone; a click on an empty spot selects the line
    ///     there, or clears. Returns false when none of the row's gestures was running.
    /// </summary>
    public bool Release(ToolContext context)
    {
        var active = Active;
        if (active == null) return false;
        if (active.HasDragged)
        {
            active.Commit(context);
            return true;
        }

        var selection = context.ViewModel.ChartEditor.Selection;
        if (ReferenceEquals(active, GroupDrag) && GroupDrag.Grabbed is { } grabbed)
        {
            GroupDrag.Cancel(context);
            EventInteractionTool.SelectLyricAlone(selection, context.Track.Selection, grabbed);
            return true;
        }

        if (ReferenceEquals(active, Marquee))
        {
            Marquee.Cancel(context);
            ClickEmpty(context);
            return true;
        }

        active.Cancel(context);
        return true;
    }

    private void ClickEmpty(ToolContext context)
    {
        var vm = context.ViewModel;
        var selection = vm.ChartEditor.Selection;
        var additive = context.Modifiers.HasFlag(KeyModifiers.Shift) || context.Modifiers.HasFlag(KeyModifiers.Control);
        if (vm.ChartEditor.ActiveVocalTrack?.Phrases is { } phrases &&
            LyricRowSelection.PhraseAt(phrases, vm.ChartEditor.Beats, context.ExactTimeMs) is { } line)
        {
            LyricRowSelection.SelectPhrase(selection, context.Track.Selection, line, additive);
            _logger.Info(AppLogCategory.Events, $"Clicked inside a lyric line; {selection.SelectedLyrics.Count} syllables selected.");
            return;
        }

        if (additive) return;
        selection.SelectedLyric = null;
        _logger.Info(AppLogCategory.Events, "Left-click empty lyric row; selection cleared.");
    }
}
