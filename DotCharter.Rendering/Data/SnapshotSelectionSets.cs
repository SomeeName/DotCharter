// The selection lookup sets every FrameSnapshot projector reads, re-hashed only when the selection version moves.
using FretAnchor = DotCharter.Core.Domain.Events.FretAnchor;
using LyricEvent = DotCharter.Core.Domain.Vocals.LyricEvent;

namespace DotCharter.Rendering.Data;

/// <summary>
///     The selected notes, chords, hand shapes, anchors, events, tones and lyrics as hash sets, so each
///     projected item asks "selected?" in O(1). One instance per <see cref="FrameSnapshot" />, shared by its
///     projectors.
/// </summary>
internal sealed class SnapshotSelectionSets
{
    internal readonly HashSet<FretAnchor> Anchors = [];
    internal readonly HashSet<Chord> Chords = [];
    internal readonly HashSet<EventPoint> Events = [];
    internal readonly HashSet<ToneChange> Tones = [];
    internal readonly HashSet<HandShape> HandShapes = [];
    internal readonly HashSet<GuitarNote> Notes = [];
    internal readonly HashSet<LyricEvent> Lyrics = new(ReferenceEqualityComparer.Instance);

    /// <summary>Last applied <see cref="SnapshotUpdateContext.SelectionVersion"/>
    /// (v0.30 leg b). MinValue forces the first Update to build the sets.</summary>
    private long _lastSelectionVersion = long.MinValue;

    /// <summary>Re-hashes the sets from <paramref name="ctx" /> unless its selection version is unchanged.</summary>
    internal void Refresh(SnapshotUpdateContext ctx)
    {
        // Indexed copies — foreach through the interface would box one
        // enumerator per collection per frame (see SnapshotUpdateContext).
        // Idle skip (v0.30 leg b): with a versioned context (SelectionVersion
        // ≥ 0) the six lookup sets are only re-hashed when the version moved —
        // during playback with a live selection that turns an O(selection)
        // per-frame cost into a long-compare. Unversioned contexts (−1, the
        // default) rebuild every frame exactly as before.
        var selectionUnchanged = ctx.SelectionVersion >= 0 &&
                                 ctx.SelectionVersion == _lastSelectionVersion;
        _lastSelectionVersion = ctx.SelectionVersion;
        if (!selectionUnchanged)
        {
            Notes.Clear();
            var selNotes = ctx.SelectedNotes;
            for (var i = 0; i < selNotes.Count; i++)
                Notes.Add(selNotes[i]);

            Chords.Clear();
            var selChords = ctx.SelectedChords;
            for (var i = 0; i < selChords.Count; i++)
                Chords.Add(selChords[i]);

            HandShapes.Clear();
            var selHandShapes = ctx.SelectedHandShapes;
            for (var i = 0; i < selHandShapes.Count; i++)
                HandShapes.Add(selHandShapes[i]);

            Anchors.Clear();
            var selAnchors = ctx.SelectedAnchors;
            for (var i = 0; i < selAnchors.Count; i++)
                Anchors.Add(selAnchors[i]);

            Events.Clear();
            var selEvents = ctx.SelectedEventPoints;
            for (var i = 0; i < selEvents.Count; i++)
                Events.Add(selEvents[i]);

            Tones.Clear();
            var selTones = ctx.SelectedTones;
            for (var i = 0; i < selTones.Count; i++)
                Tones.Add(selTones[i]);

            Lyrics.Clear();
            var selLyrics = ctx.SelectedLyrics;
            for (var i = 0; i < selLyrics.Count; i++)
                Lyrics.Add(selLyrics[i]);
        }
    }
}
