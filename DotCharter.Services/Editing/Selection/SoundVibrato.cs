namespace DotCharter.Services.Editing.Selection;

/// <summary>How the inspector writes vibrato: the depth goes with the flag.</summary>
public static class SoundVibrato
{
    /// <summary>
    ///     THE way this panel writes vibrato: depth goes with the flag.
    ///     <para>
    ///         <c>SngFromDomainMapper</c> ORs the RS vibrato bit from
    ///         <c>note.Vibrato || note.VibratoStrength &gt; 0</c>, so a sound left
    ///         at <c>Vibrato=false, VibratoStrength=80</c> — what an import
    ///         produces and what clearing only the flag leaves behind — still
    ///         exports as vibrato. The two single-chip handlers folded the depth
    ///         in; the bulk verbs (<c>ResetNoteFlags</c>,
    ///         <c>ApplyNoteValuesToAll</c>) wrote the flag alone, so "Reset"
    ///         appeared to clear vibrato and the psarc still played it.
    ///     </para>
    ///     <para>
    ///         Setting it TRUE never invents a depth: RS writes
    ///         <c>max(strength, 80)</c> on export, and an imported depth the user
    ///         is re-enabling is theirs to keep.
    ///     </para>
    /// </summary>
    public static void Set(IGuitarSound sound, bool on)
    {
        sound.Vibrato = on;
        if (!on) sound.VibratoStrength = 0;
    }
}
