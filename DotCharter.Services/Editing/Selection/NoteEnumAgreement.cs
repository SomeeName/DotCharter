namespace DotCharter.Services.Editing.Selection;

/// <summary>
///     Whether the selection AGREED on each of the four enum pickers, recorded
///     at sync time. <c>null</c> = mixed.
///     <para>
///         The seven binary techniques render as tri-state chips, so
///         <see cref="NoteFlagAgreement" /> can hand "mixed" straight to the
///         UI. <c>Seg</c> has no indeterminate state, so Mute / HOPO /
///         Harmonic / Picking show the FIRST selected sound's value — which is
///         a display compromise, not a claim about the rest. "Apply current
///         values to all" read those four straight off the pickers and wrote
///         them unconditionally, so on a mixed selection one click stamped the
///         first sound's palm mute (or HOPO, or pinch harmonic, or slap/pop) on
///         every other one — while the same method carefully skipped every
///         indeterminate CHIP, which is the contract it documents.
///     </para>
///     <para>
///         Nothing is lost by skipping a mixed picker: the per-field handlers
///         (<c>OnNoteMuteChanged</c> and its three siblings) already
///         write through <c>ApplyNoteMutation</c> to the WHOLE
///         selection, so a value the user actually chose has been applied to
///         everything before this verb is reachable — which is why
///         <c>RecordEnumAsAgreed</c> marks it agreed on the way past.
///     </para>
/// </summary>
public readonly record struct NoteEnumAgreement(int? Mute, int? Hopo, int? Harmonic, int? BassPicking)
{
    public static NoteEnumAgreement Over(IReadOnlyList<GuitarNote> notes)
    {
        if (notes.Count == 0) return default;

        var first = notes[0];
        int? mute = (int)first.Mute;
        int? hopo = (int)first.Hopo;
        int? harmonic = (int)first.Harmonic;
        int? picking = (int)first.BassPicking;

        for (var i = 1; i < notes.Count; i++)
        {
            var n = notes[i];
            if (mute.HasValue && mute.Value != (int)n.Mute) mute = null;
            if (hopo.HasValue && hopo.Value != (int)n.Hopo) hopo = null;
            if (harmonic.HasValue && harmonic.Value != (int)n.Harmonic) harmonic = null;
            if (picking.HasValue && picking.Value != (int)n.BassPicking) picking = null;
        }

        return new NoteEnumAgreement(mute, hopo, harmonic, picking);
    }

    /// <summary>Writes every picker the selection agreed on onto <paramref name="note" />; a
    /// mixed picker shows only the first sound's value, so it is left alone.</summary>
    public void ApplyTo(GuitarNote note)
    {
        if (Mute.HasValue) note.Mute = (MuteType)Mute.Value;
        if (Hopo.HasValue) note.Hopo = (HopoType)Hopo.Value;
        if (Harmonic.HasValue) note.Harmonic = (HarmonicType)Harmonic.Value;
        if (BassPicking.HasValue) note.BassPicking = (BassPickingType)BassPicking.Value;
    }
}
