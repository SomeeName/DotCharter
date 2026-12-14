using System.Collections.ObjectModel;
using DotCharter.Services.Editing;

namespace DotCharter.Services.Audio.Coordination;

/// <summary>
///     A frozen copy of the chart lists the audio timer thread reads: notes, chords, beats, hand shapes and fret-hand
///     positions of the active level, and the arrangement they belong to. The UI thread owns and edits the live
///     collections; <see cref="AudioPlaybackCoordinator" /> copies them here on the UI thread after each edit and the
///     timer thread reads only this copy, so a click scan or a synth upload never sees a list half way through an edit.
///     The lists are read-only; the note and chord objects in them are the editor's own, not copies.
/// </summary>
public sealed class PlaybackChartSnapshot
{
    /// <summary>No chart: every list empty.</summary>
    public static readonly PlaybackChartSnapshot Empty = new(default, null, [], [], [], [], []);

    private PlaybackChartSnapshot(PlaybackChartKey key, Arrangement? arrangement, GuitarNote[] notes, Chord[] chords,
        BeatMarker[] beats, HandShape[] handShapes, FretAnchor[] anchors)
    {
        Key = key;
        Arrangement = arrangement;
        Notes = Array.AsReadOnly(notes);
        Chords = Array.AsReadOnly(chords);
        Beats = Array.AsReadOnly(beats);
        HandShapes = Array.AsReadOnly(handShapes);
        Anchors = Array.AsReadOnly(anchors);
    }

    /// <summary>What the copy was taken from; a different key means the chart changed since.</summary>
    public PlaybackChartKey Key { get; }

    public Arrangement? Arrangement { get; }
    public ReadOnlyCollection<GuitarNote> Notes { get; }
    public ReadOnlyCollection<Chord> Chords { get; }
    public ReadOnlyCollection<BeatMarker> Beats { get; }
    public ReadOnlyCollection<HandShape> HandShapes { get; }
    public ReadOnlyCollection<FretAnchor> Anchors { get; }

    /// <summary>Copies the editor's lists. UI thread only: that is the thread that edits them.</summary>
    public static PlaybackChartSnapshot Take(IChartEditorSurface editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        return new PlaybackChartSnapshot(PlaybackChartKey.Of(editor), editor.ActiveArrangement, [.. editor.PlacedNotes],
            [.. editor.PlacedChords], [.. editor.Beats], [.. editor.HandShapes], [.. editor.Anchors]);
    }
}

/// <summary>
///     Which lists a <see cref="PlaybackChartSnapshot" /> was copied from, their sizes and the chart revisions at the
///     time. Cheap to take (no allocation), so the UI thread can compare it on every playhead publish. The revisions
///     catch an edit inside a list (a note moved), the sizes an add or remove that bumps no revision, and the list
///     references an arrangement or level switch.
/// </summary>
public readonly record struct PlaybackChartKey(
    ChartProject? Project,
    long ProjectRevision,
    Arrangement? Arrangement,
    long ArrangementRevision,
    ObservableCollection<GuitarNote>? Notes,
    int NoteCount,
    ObservableCollection<Chord>? Chords,
    int ChordCount,
    ObservableCollection<BeatMarker>? Beats,
    int BeatCount,
    ObservableCollection<HandShape>? HandShapes,
    int HandShapeCount,
    ObservableCollection<FretAnchor>? Anchors,
    int AnchorCount)
{
    /// <summary>The key of the editor's lists as they are now. UI thread only.</summary>
    public static PlaybackChartKey Of(IChartEditorSurface editor)
    {
        var project = editor.ActiveProject;
        var arrangement = editor.ActiveArrangement;
        var notes = editor.PlacedNotes;
        var chords = editor.PlacedChords;
        var beats = editor.Beats;
        var handShapes = editor.HandShapes;
        var anchors = editor.Anchors;
        return new PlaybackChartKey(project, project?.GetRevision() ?? 0, arrangement, arrangement?.GetRevision() ?? 0,
            notes, notes.Count, chords, chords.Count, beats, beats.Count, handShapes, handShapes.Count, anchors,
            anchors.Count);
    }
}
