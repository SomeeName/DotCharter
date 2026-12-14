namespace DotCharter.Services.Editing.Anchors;

/// <summary>
///     Which hand-position anchors travel with a note that moves in time: the one sitting exactly on a moved
///     sound's old position, but only when every note and chord at that position moves too. An anchor that still governs
///     a sound staying behind is left where it is, and so is one whose new position another anchor already holds.
/// </summary>
internal static class AnchorCarry
{
    public static IReadOnlyList<FretAnchor> Under(
        IEnumerable<FretAnchor> anchors,
        IReadOnlyCollection<GuitarNote> notes,
        IReadOnlyCollection<Chord> chords,
        IReadOnlyCollection<GuitarNote> movedNotes,
        IReadOnlyCollection<Chord> movedChords,
        Func<FractionalPosition, FractionalPosition> map)
    {
        var moving = movedNotes.Select(n => n.Position).Concat(movedChords.Select(c => c.Position)).ToHashSet();
        var staying = notes.Except(movedNotes).Select(n => n.Position)
            .Concat(chords.Except(movedChords).Select(c => c.Position))
            .ToHashSet();
        var anchorList = anchors.ToList();
        var carried = anchorList.Where(a => moving.Contains(a.Position) && !staying.Contains(a.Position)).ToList();
        var held = anchorList.Except(carried).Select(a => a.Position).ToHashSet();
        return carried.Where(a => map(a.Position) != a.Position && held.Add(map(a.Position))).ToList();
    }
}
