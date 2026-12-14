using DotCharter.Services.State;

namespace DotCharter.Services.Editing.ChordShapes;

/// <summary>
///     Picking an existing shape for chords and hand shapes, as the chord template editor's shape dropdown does: each
///     chord and hand shape points at the target, each chord's notes take the target's frets (keeping their own
///     techniques), and a template the move leaves with no user goes in the same undo node. The editor and the
///     applyChordTemplate step both build their edit here.
/// </summary>
public static class ChordTemplateSwitch
{
    /// <summary>The one undoable action that points <paramref name="chords" /> and <paramref name="handShapes" /> at <paramref name="target" />.</summary>
    public static IChartAction Build(Arrangement? arrangement, ChordTemplate target, List<Chord> chords, List<HandShape> handShapes,
        IChartEditorSurface? editor)
    {
        ArgumentNullException.ThrowIfNull(target);
        var newChords = chords.Select(c =>
        {
            var moved = c.Clone();
            moved.TemplateId = target.Id;
            moved.ChordNotes = ChordNoteProjection.OnTo(moved, target);
            return moved;
        }).ToList();
        var newHandShapes = handShapes.Select(h =>
        {
            var moved = h.Clone();
            moved.TemplateId = target.Id;
            return moved;
        }).ToList();

        var redraw = editor is null ? null : new Action(editor.RequestRedraw);
        return StrandedShapes.Wrap(arrangement, new SwitchTemplateAction(chords, newChords, handShapes, newHandShapes, editor), redraw);
    }
}
