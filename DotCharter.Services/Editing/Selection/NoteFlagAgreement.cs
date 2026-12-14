namespace DotCharter.Services.Editing.Selection;

/// <summary>
///     The seven note flags the chips show, resolved in ONE pass.
///     <para>
///         They were seven <see cref="TriState.AllSame{T}" /> calls over a
///         <c>SelectedNotes.ToList()</c> snapshot: eight walks of the selection
///         plus a full copy of it — and this whole sync runs TWICE per
///         selection edit, because the selection service re-derives its scalar
///         <c>SelectedNote</c> from inside its own <c>CollectionChanged</c>
///         handler and this view model is signalled on both. On a 5,000-note
///         selection that is ~80,000 element reads and 10,000 copied references
///         per keypress, for seven tri-state chips.
///     </para>
///     <para>
///         Answer-for-answer the same: each field latches to <c>null</c> on the
///         first note that disagrees, exactly as its own pass short-circuited,
///         and an empty list leaves every field <c>null</c>
///         (<c>default</c>) — <see cref="TriState.AllSame{T}" />'s answer for
///         nothing.
///     </para>
/// </summary>
public readonly record struct NoteFlagAgreement(
    bool? Accent, bool? Vibrato, bool? LinkNext, bool? PassOtherNotes,
    bool? Ignore, bool? Tremolo, bool? UnpitchedSlide)
{
    public static NoteFlagAgreement Over(IReadOnlyList<GuitarNote> notes)
    {
        if (notes.Count == 0) return default;

        var first = notes[0];
        bool? accent = first.Accent;
        bool? vibrato = first.Vibrato;
        bool? linkNext = first.LinkNext;
        bool? passOther = first.PassOtherNotes;
        bool? ignore = first.Ignore;
        bool? tremolo = first.Tremolo;
        bool? unpitched = first.UnpitchedSlide;

        for (var i = 1; i < notes.Count; i++)
        {
            var n = notes[i];
            if (accent.HasValue && accent.Value != n.Accent) accent = null;
            if (vibrato.HasValue && vibrato.Value != n.Vibrato) vibrato = null;
            if (linkNext.HasValue && linkNext.Value != n.LinkNext) linkNext = null;
            if (passOther.HasValue && passOther.Value != n.PassOtherNotes) passOther = null;
            if (ignore.HasValue && ignore.Value != n.Ignore) ignore = null;
            if (tremolo.HasValue && tremolo.Value != n.Tremolo) tremolo = null;
            if (unpitched.HasValue && unpitched.Value != n.UnpitchedSlide) unpitched = null;
        }

        return new NoteFlagAgreement(accent, vibrato, linkNext, passOther, ignore, tremolo, unpitched);
    }

    /// <summary>Writes every flag that has a value onto <paramref name="note" /> and leaves the
    /// mixed ones alone: "apply current values to all" with the chips as they stand.</summary>
    public void ApplyTo(GuitarNote note)
    {
        if (Accent.HasValue) note.Accent = Accent.Value;
        if (Vibrato.HasValue) SoundVibrato.Set(note, Vibrato.Value);
        if (LinkNext.HasValue) note.LinkNext = LinkNext.Value;
        if (PassOtherNotes.HasValue) note.PassOtherNotes = PassOtherNotes.Value;
        if (Ignore.HasValue) note.Ignore = Ignore.Value;
        if (Tremolo.HasValue) note.Tremolo = Tremolo.Value;
        if (UnpitchedSlide.HasValue) note.UnpitchedSlide = UnpitchedSlide.Value;
    }
}
