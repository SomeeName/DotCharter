namespace DotCharter.Services.Editing.Selection;

/// <summary>
///     The chord side of <see cref="NoteFlagAgreement" /> — five flags, one
///     pass, same latch-to-null semantics.
/// </summary>
public readonly record struct ChordFlagAgreement(
    bool? Accent, bool? SplitIntoNotes, bool? ForceNoNotes, bool? PassOtherNotes, bool? Ignore)
{
    public static ChordFlagAgreement Over(IReadOnlyList<Chord> chords)
    {
        if (chords.Count == 0) return default;

        var first = chords[0];
        bool? accent = first.Accent;
        bool? split = first.SplitIntoNotes;
        bool? forceNoNotes = first.ForceNoNotes;
        bool? passOther = first.PassOtherNotes;
        bool? ignore = first.Ignore;

        for (var i = 1; i < chords.Count; i++)
        {
            var c = chords[i];
            if (accent.HasValue && accent.Value != c.Accent) accent = null;
            if (split.HasValue && split.Value != c.SplitIntoNotes) split = null;
            if (forceNoNotes.HasValue && forceNoNotes.Value != c.ForceNoNotes) forceNoNotes = null;
            if (passOther.HasValue && passOther.Value != c.PassOtherNotes) passOther = null;
            if (ignore.HasValue && ignore.Value != c.Ignore) ignore = null;
        }

        return new ChordFlagAgreement(accent, split, forceNoNotes, passOther, ignore);
    }

    /// <summary>Writes every flag that has a value onto <paramref name="chord" /> and leaves the
    /// mixed ones alone. Ignore goes through <c>Chord.AuthorWholeIgnore</c>, as the chip does.</summary>
    public void ApplyTo(Chord chord)
    {
        if (Accent.HasValue) chord.Accent = Accent.Value;
        if (SplitIntoNotes.HasValue) chord.SplitIntoNotes = SplitIntoNotes.Value;
        if (ForceNoNotes.HasValue) chord.ForceNoNotes = ForceNoNotes.Value;
        if (PassOtherNotes.HasValue) chord.PassOtherNotes = PassOtherNotes.Value;
        if (Ignore.HasValue) chord.AuthorWholeIgnore(Ignore.Value);
    }
}
