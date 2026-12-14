using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Validation;

/// <summary>
///     The Issues-tab fix for L15 when two chords that play the same strings on the same frets sit at one spot: one
///     of them goes, and the one that stays is the one on the template of the hand shape over the spot, so the grip the
///     hand holds keeps its chord. With no hand shape there, or both on its template, the later copy goes. Chords that
///     differ, or a single note on a chord's string, are not this fix's: which sound is meant is the charter's call.
/// </summary>
public static class DuplicateChordFix
{
    /// <summary>One undo step that removes the extra copy, or null when the finding is not two identical chords.</summary>
    public static IChartAction? For(ChartLevel level, ArrangementIssue issue)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(issue);
        if (issue is not { Type: ArrangementIssueType.OverlappingNotes, Chord: { } chord } || !level.Chords.Contains(chord)) return null;

        var twins = level.Chords.Where(c => c.Position == chord.Position && SameGrip(c, chord)).ToList();
        if (twins.Count < 2) return null;

        var shape = level.HandShapes.FirstOrDefault(h => h.Covers(chord.Position));
        var keep = twins.FirstOrDefault(c => shape != null && c.TemplateId == shape.TemplateId) ?? twins[0];
        return new RemoveChordsAction(level.Chords, twins.Where(c => !ReferenceEquals(c, keep)).ToList());
    }

    // Same strings on the same frets; techniques may differ (the copy is the slip, not a second sound).
    private static bool SameGrip(Chord a, Chord b) =>
        a.ChordNotes.Count == b.ChordNotes.Count
        && a.ChordNotes.All(n => b.ChordNotes.Any(m => m.StringIndex == n.StringIndex && m.Fret == n.Fret));
}
