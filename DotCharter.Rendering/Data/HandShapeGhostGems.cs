using DotCharter.Rendering.Data.Render;

namespace DotCharter.Rendering.Data;

/// <summary>
///     The 2D timeline's GHOST gems for one hand-shape bar: which strings the bar shows as ghosts and
///     where each one sits. Pure and allocation-free; <see cref="FrameSnapshot" /> calls it for every
///     visible bar each frame.
/// </summary>
internal static class HandShapeGhostGems
{
    /// <summary>
    ///     The ghost strings a bar shows: its authored mask (the shape's own, else its template's), or, when
    ///     neither is authored, the grip frets its first pitched onset does not strike. That is the rule the
    ///     inspector's Ghost column ticks by (<c>GhostGems.IndexOpeningGhostMasks</c>), so a string the inspector
    ///     shows as a ghost is drawn as one.
    /// </summary>
    internal static int Shown(ChordTemplate template, HandShape shape, IList<GuitarNote> notes, IList<Chord> chords)
    {
        if (shape.GhostMask.HasValue || template.GhostMask != 0) return shape.GetGhostMask(template);
        if (!TryOpening(shape, notes, chords, out var opening)) return 0;

        var struck = 0;
        for (var i = FirstAtOrAfter(notes, opening); i < notes.Count && notes[i].Position == opening; i++)
            struck |= StruckBit(template, notes[i].StringIndex, notes[i].Fret, notes[i].Mute);

        for (var i = FirstAtOrAfter(chords, opening); i < chords.Count && chords[i].Position == opening; i++)
        {
            var chordNotes = chords[i].ChordNotes;
            for (var n = 0; n < chordNotes.Count; n++)
                struck |= StruckBit(template, chordNotes[n].StringIndex, chordNotes[n].Fret, chordNotes[n].Mute);
        }

        var grip = 0;
        foreach (var stringIndex in template.Frets.Keys) grip |= ChordTemplate.GhostBit(stringIndex);
        return grip & ~struck;
    }

    /// <summary>The first position inside the bar where a note or chord sounds a pitch (a fully muted
    /// strike is not one), or false when the bar covers none.</summary>
    private static bool TryOpening(HandShape shape, IList<GuitarNote> notes, IList<Chord> chords, out FractionalPosition opening)
    {
        var n = FirstAtOrAfter(notes, shape.Position);
        while (n < notes.Count && !IsPitched(notes[n].Fret, notes[n].Mute)) n++;

        var c = FirstAtOrAfter(chords, shape.Position);
        while (c < chords.Count && !SoundsAPitch(chords[c])) c++;

        var found = n < notes.Count || c < chords.Count;
        opening = n == notes.Count ? (c < chords.Count ? chords[c].Position : default)
            : c == chords.Count || notes[n].Position <= chords[c].Position ? notes[n].Position : chords[c].Position;
        return found && shape.Covers(opening);
    }

    private static bool IsPitched(int fret, MuteType mute) => fret >= 0 && mute != MuteType.Full;

    private static bool SoundsAPitch(Chord chord)
    {
        var chordNotes = chord.ChordNotes;
        for (var n = 0; n < chordNotes.Count; n++)
        {
            if (IsPitched(chordNotes[n].Fret, chordNotes[n].Mute)) return true;
        }

        return false;
    }

    private static int StruckBit(ChordTemplate template, int stringIndex, int fret, MuteType mute) =>
        IsPitched(fret, mute) && template.GetFret(stringIndex) == fret ? ChordTemplate.GhostBit(stringIndex) : 0;

    /// <summary>
    ///     The bar's ghost gems: each ghost string's held fret, and which of them a played
    ///     gem also sits on at the bar's start (binary search over the start-sorted sounds — a
    ///     ghost bar is rare, a level is not small).
    /// </summary>
    internal static void Fill(ref RenderHandShape bar, ChordTemplate template, int ghosts,
        FractionalPosition start, IList<GuitarNote> notes, IList<Chord> chords)
    {
        for (var s = 0; s < RenderHandShape.MaxGhostStrings; s++)
        {
            if ((ghosts & ChordTemplate.GhostBit(s)) == 0 || !template.Frets.TryGetValue(s, out var fret)) continue;
            bar.GhostMask |= 1 << s;
            bar.GhostFrets |= (ulong)(byte)Math.Clamp(fret, 0, 255) << (s * 8);
        }

        for (var i = FirstAtOrAfter(notes, start); i < notes.Count && notes[i].Position == start; i++)
        {
            if ((bar.GhostMask & (1 << Math.Clamp(notes[i].StringIndex, 0, 30))) != 0)
                bar.GhostNudgeMask |= 1 << notes[i].StringIndex;
        }

        for (var i = FirstAtOrAfter(chords, start); i < chords.Count && chords[i].Position == start; i++)
        {
            var chordNotes = chords[i].ChordNotes;
            for (var n = 0; n < chordNotes.Count; n++)
            {
                if ((bar.GhostMask & (1 << Math.Clamp(chordNotes[n].StringIndex, 0, 30))) != 0)
                    bar.GhostNudgeMask |= 1 << chordNotes[n].StringIndex;
            }
        }
    }

    private static int FirstAtOrAfter(IList<GuitarNote> sorted, FractionalPosition position)
    {
        int lo = 0, hi = sorted.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) >> 1;
            if (sorted[mid].Position < position) lo = mid + 1;
            else hi = mid;
        }

        return lo;
    }

    private static int FirstAtOrAfter(IList<Chord> sorted, FractionalPosition position)
    {
        int lo = 0, hi = sorted.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) >> 1;
            if (sorted[mid].Position < position) lo = mid + 1;
            else hi = mid;
        }

        return lo;
    }
}
