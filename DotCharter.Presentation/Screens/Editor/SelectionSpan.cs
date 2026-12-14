using DotCharter.Core.Domain.Events;
using DotCharter.Core.Domain.Primitives;
using DotCharter.Core.Timing;
using DotCharter.Services.Editing.Selection;

namespace DotCharter.Presentation.Screens.Editor;

/// <summary>Where the editor's selection of notes and chords starts and ends, for the verbs that act on its bars.</summary>
public static class SelectionSpan
{
    /// <summary>The first and last selected note or chord, or null when nothing is selected.</summary>
    public static (FractionalPosition First, FractionalPosition Last)? Of(ISelectionService selection)
    {
        var positions = selection.SelectedNotes.Select(n => n.Position).Concat(selection.SelectedChords.Select(c => c.Position)).ToList();
        return positions.Count == 0 ? null : (positions.Min(), positions.Max());
    }

    /// <summary>The selection's span, or the playhead's position at both ends when nothing is selected.</summary>
    public static (FractionalPosition First, FractionalPosition Last) OrPlayhead(ISelectionService selection, double playheadMs,
        IList<BeatMarker> beats)
    {
        if (Of(selection) is { } span) return span;
        var at = TimelineMath.PositionFromMs(playheadMs, beats);
        return (at, at);
    }
}
