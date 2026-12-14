namespace DotCharter.Services.Editing.Selection;

/// <summary>What the string-edit mask targets in a chord: the rule every per-string inspector verb asks.</summary>
public static class StringMaskTargets
{
    /// <summary>
    ///     THE per-string targeting rule for a chord, in one place: the notes
    ///     whose string the mask includes, in string order.
    ///     <para>
    ///         A plain static so it is unit-testable without the full inspector
    ///         view-model graph — the same reason <see cref="TriState.AllSame{T}" />
    ///         is (<c>NoteTechniqueChipBehaviorTests</c>).
    ///     </para>
    ///     <para>
    ///         An EMPTY mask includes every string, which is what makes the mask
    ///         a strict no-op until the user sets one. The inspector must not
    ///         ask a DIFFERENT selector (<c>ChordStringTargets</c>, defaulting
    ///         to every string SELECTED) and fall back to the bend target's
    ///         single string when it was empty — the two would disagree in both
    ///         directions and a mask set on the lane headers would do nothing here.
    ///     </para>
    /// </summary>
    public static IReadOnlyList<ChordNote> MaskedChordNotes(
        IEnumerable<ChordNote> chordNotes, StringEditMask mask) =>
        chordNotes.Where(n => mask.Includes(n.StringIndex))
            .OrderBy(n => n.StringIndex)
            .ToArray();

    /// <summary>The strings of <paramref name="chordNotes" /> the mask names EXPLICITLY, in chord order;
    /// empty when the mask is set and names none of them (an empty mask names none either).</summary>
    public static List<int> ExplicitStrings(IEnumerable<ChordNote> chordNotes, StringEditMask mask) =>
        chordNotes.Where(n => mask.IsExplicit(n.StringIndex)).Select(n => n.StringIndex).ToList();

    /// <summary>True when a set mask leaves <paramref name="stringIndex" /> out; an empty mask excludes nothing.</summary>
    public static bool Excludes(StringEditMask mask, int stringIndex) =>
        !mask.IsEmpty && !mask.Includes(stringIndex);
}
