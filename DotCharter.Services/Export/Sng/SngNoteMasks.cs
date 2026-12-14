using DotCharter.Services.Export.Sng.Model;

namespace DotCharter.Services.Export.Sng;

/// <summary>
/// The SNG note masks for a single note, a chord and a chord note, split out of
/// <see cref="SngFromDomainMapper" />. Every technique bit reads the sound the way
/// Rocksmith gets it (<see cref="RocksmithMarks" />), so a left-hand tap sets the hammer-on bit.
/// </summary>
internal static class SngNoteMasks
{
    /// <summary>SNG note mask for a single note.
    /// Reference: XmlToSngNote.fs createMaskForNote.</summary>
    internal static uint CreateMaskForNote(
        GuitarNote note, short parentPrev, bool isArpeggio, int sustainMs, int bendCount,
        sbyte slideTo, sbyte slideUnpitchTo)
    {
        var mask = RsNoteMask.Single;
        var hopo = RocksmithMarks.Hopo(note);
        if (note.Fret == 0) mask |= RsNoteMask.Open;
        if (sustainMs > 0) mask |= RsNoteMask.Sustain;
        if (slideTo != -1) mask |= RsNoteMask.Slide;
        if (slideUnpitchTo != -1) mask |= RsNoteMask.UnpitchedSlide;
        if (hopo == HopoType.Tap) mask |= RsNoteMask.Tap;
        if (note.Vibrato || note.VibratoStrength > 0) mask |= RsNoteMask.Vibrato;
        if (bendCount > 0) mask |= RsNoteMask.Bend;
        if (parentPrev != -1) mask |= RsNoteMask.Child;
        if (isArpeggio) mask |= RsNoteMask.Arpeggio;

        if (note.LinkNext) mask |= RsNoteMask.Parent;
        if (RocksmithMarks.Accent(note)) mask |= RsNoteMask.Accent;
        if (note.Tremolo) mask |= RsNoteMask.Tremolo;
        if (note.Mute == MuteType.Full) mask |= RsNoteMask.Mute;
        if (note.Mute == MuteType.Palm) mask |= RsNoteMask.PalmMute;
        if (hopo == HopoType.HammerOn) mask |= RsNoteMask.HammerOn;
        if (hopo == HopoType.PullOff) mask |= RsNoteMask.PullOff;
        if (note.Harmonic == HarmonicType.Normal) mask |= RsNoteMask.Harmonic;
        if (note.Harmonic == HarmonicType.Pinch) mask |= RsNoteMask.PinchHarmonic;
        if (note.Ignore) mask |= RsNoteMask.Ignore;
        if (note.BassPicking == BassPickingType.Pop) mask |= RsNoteMask.Pluck;
        if (note.BassPicking == BassPickingType.Slap) mask |= RsNoteMask.Slap;

        return mask;
    }

    /// <summary>SNG note mask for a chord.
    /// Reference: XmlToSngNote.fs createMaskForChord.</summary>
    internal static uint CreateMaskForChord(
        Chord chord, RsChordTemplate? template, int sustainMs, int chordNotesId, bool hasChordNotes, bool isArpeggio)
    {
        var mask = RsNoteMask.Chord;
        if (template != null && template.Frets.Count(f => f != -1) == 2) mask |= RsNoteMask.DoubleStop;
        if (hasChordNotes) mask |= RsNoteMask.ChordPanel;
        if (template != null && (template.Mask & 0x1) != 0) mask |= RsNoteMask.Arpeggio;
        if (sustainMs > 0) mask |= RsNoteMask.Sustain;
        if (chordNotesId != -1) mask |= RsNoteMask.ChordNotes;
        if (isArpeggio) mask |= RsNoteMask.Arpeggio;

        if (RocksmithMarks.Accent(chord)) mask |= RsNoteMask.Accent;
        if (chord.IsFullyMuted()) mask |= RsNoteMask.FretHandMute;
        if (chord.Ignore) mask |= RsNoteMask.Ignore;
        if (chord.HasLinkNext()) mask |= RsNoteMask.Parent;
        if (chord.IsPalmMuted()) mask |= RsNoteMask.PalmMute;

        return mask;
    }

    /// <summary>SNG note mask for a chord note (no Single/Child bits).
    /// Reference: XmlToSngNote.fs createMaskForChordNote.</summary>
    internal static uint CreateMaskForChordNote(ChordNote note, int sustainMs)
    {
        var mask = 0u;
        var hopo = RocksmithMarks.Hopo(note);
        if (note.Fret == 0) mask |= RsNoteMask.Open;
        if (sustainMs > 0) mask |= RsNoteMask.Sustain;
        if (note.SlideTo.HasValue && !note.UnpitchedSlide) mask |= RsNoteMask.Slide;
        if (note.SlideTo.HasValue && note.UnpitchedSlide) mask |= RsNoteMask.UnpitchedSlide;
        if (note.Vibrato || note.VibratoStrength > 0) mask |= RsNoteMask.Vibrato;
        if (note.BendValues.Count > 0) mask |= RsNoteMask.Bend;
        if (hopo == HopoType.Tap) mask |= RsNoteMask.Tap;

        if (note.LinkNext) mask |= RsNoteMask.Parent;
        if (note.Ignore) mask |= RsNoteMask.Ignore;
        // Accent IS modeled per chord note (ChordNote : IGuitarSound) — the rscp
        // and XML writers both emit it, so dropping it here made an accent
        // survive a save but vanish from the exported psarc.
        if (RocksmithMarks.Accent(note)) mask |= RsNoteMask.Accent;
        if (note.Tremolo) mask |= RsNoteMask.Tremolo;
        if (note.Mute == MuteType.Full) mask |= RsNoteMask.Mute;
        if (note.Mute == MuteType.Palm) mask |= RsNoteMask.PalmMute;
        if (hopo == HopoType.HammerOn) mask |= RsNoteMask.HammerOn;
        if (hopo == HopoType.PullOff) mask |= RsNoteMask.PullOff;
        if (note.Harmonic == HarmonicType.Normal) mask |= RsNoteMask.Harmonic;
        if (note.Harmonic == HarmonicType.Pinch) mask |= RsNoteMask.PinchHarmonic;
        if (note.BassPicking == BassPickingType.Pop) mask |= RsNoteMask.Pluck;
        if (note.BassPicking == BassPickingType.Slap) mask |= RsNoteMask.Slap;

        return mask;
    }
}
