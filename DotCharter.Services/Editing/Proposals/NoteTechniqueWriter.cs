using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Writes a <see cref="NoteTechniques" /> onto one sound. The flags that share a field (harmonic and pinch harmonic,
///     palm mute and mute, tap and hammer-on and pull-off, slap and pop) behave like the inspector's chips: turning one on
///     replaces the other, turning one off clears only itself.
/// </summary>
internal static class NoteTechniqueWriter
{
    public static NoteEditPlan? Write(IGuitarSound sound, FractionalPosition at, NoteTechniques t)
    {
        sound.Harmonic = Pick(sound.Harmonic, HarmonicType.None, (HarmonicType.Normal, t.Harmonic), (HarmonicType.Pinch, t.PinchHarmonic));
        sound.Mute = Pick(sound.Mute, MuteType.None, (MuteType.Palm, t.PalmMute), (MuteType.Full, t.Mute));
        sound.Hopo = Pick(sound.Hopo, HopoType.None, (HopoType.Tap, t.Tap), (HopoType.HammerOn, t.HammerOn), (HopoType.PullOff, t.PullOff));
        sound.BassPicking = Pick(sound.BassPicking, BassPickingType.None, (BassPickingType.Slap, t.Slap), (BassPickingType.Pop, t.Pop));
        sound.Tremolo = t.Tremolo ?? sound.Tremolo;
        sound.Accent = t.Accent ?? sound.Accent;
        sound.Staccato = t.Staccato ?? sound.Staccato;
        sound.SlideIn = t.SlideIn ?? sound.SlideIn;
        if (SlideInStart(sound, t) is { } refused) return refused;
        sound.LeftHandTap = t.LeftHandTap ?? sound.LeftHandTap;
        sound.PickScrape = t.PickScrape ?? sound.PickScrape;
        sound.LinkNext = t.LinkNext ?? sound.LinkNext;
        if (t.Ignore is { } ignore) SetIgnore(sound, ignore);
        return Vibrato(sound, t) ?? NoteOnly(sound, t) ?? Slide(sound, t) ?? Bend(sound, at, t);
    }

    // A slide-in's start fret: 0 clears it, so the start follows the hand position again. It needs the mark and must
    // lie on the mark's side of the note; a sound without the mark keeps no start fret.
    private static NoteEditPlan? SlideInStart(IGuitarSound sound, NoteTechniques t)
    {
        if (sound.SlideIn == SlideInDirection.None)
        {
            sound.SlideInFret = null;
            return t.SlideInFret is > 0 ? NoteEditPlan.Refused(Codes.Malformed, "slideInFret needs a slide-in (give slideIn fromBelow or fromAbove)") : null;
        }

        if (t.SlideInFret is not { } fret) return null;
        if (fret == 0)
        {
            sound.SlideInFret = null;
            return null;
        }

        var below = sound.SlideIn == SlideInDirection.FromBelow;
        if (fret < 1 || fret > FretLimits.MaxFret || (below ? fret >= sound.Fret : fret <= sound.Fret))
            return NoteEditPlan.Refused(Codes.Malformed, $"slideInFret {fret} is not {(below ? "below" : "above")} the note's fret {sound.Fret}");
        sound.SlideInFret = fret;
        return null;
    }

    // The vibrato goes through the editor's own write (off clears the depth); a depth needs the vibrato on, as the inspector writes it.
    private static NoteEditPlan? Vibrato(IGuitarSound sound, NoteTechniques t)
    {
        if (t.Vibrato is { } on) SelectedNoteMutationCommands.SetVibrato(sound, on);
        if (t.VibratoStrength is not { } strength) return null;
        if (!sound.Vibrato) return NoteEditPlan.Refused(Codes.Malformed, "vibratoStrength needs the vibrato on (give vibrato true)");
        if (strength is < 0 or > short.MaxValue) return NoteEditPlan.Refused(Codes.Malformed, $"vibratoStrength {strength} is not 0 to {short.MaxValue}");
        sound.VibratoStrength = strength;
        return null;
    }

    // The inspector's single-note fields: pick direction, the fretting finger and pass other notes; a chord has none of them.
    private static NoteEditPlan? NoteOnly(IGuitarSound sound, NoteTechniques t)
    {
        if (t.PickDirection is null && t.Finger is null && t.PassOtherNotes is null) return null;
        if (sound is not GuitarNote note)
            return NoteEditPlan.Refused(Codes.Malformed, "pickDirection, finger and passOtherNotes are single-note fields (a chord takes strum)");
        if (t.Finger is < -1 or > 4) return NoteEditPlan.Refused(Codes.FingerInvalid, $"finger {t.Finger} is not -1 (none), 0 (thumb) or 1 to 4");
        note.PickDirection = t.PickDirection ?? note.PickDirection;
        note.LeftHandFinger = t.Finger ?? note.LeftHandFinger;
        note.PassOtherNotes = t.PassOtherNotes ?? note.PassOtherNotes;
        return null;
    }

    private static T Pick<T>(T current, T none, params (T Value, bool? On)[] flags) where T : struct, Enum
    {
        foreach (var (value, on) in flags)
        {
            if (on == true) current = value;
            else if (on == false && EqualityComparer<T>.Default.Equals(current, value)) current = none;
        }

        return current;
    }

    private static void SetIgnore(IGuitarSound sound, bool ignore)
    {
        if (sound is GuitarNote note)
        {
            note.Ignore = ignore;
            note.IgnoreDerived = false;
        }
        else if (sound is ChordNote chordNote)
        {
            chordNote.Ignore = ignore;
        }
    }

    // A slide target of -1 clears the slide; any other target is a fret on the neck other than the note's own.
    private static NoteEditPlan? Slide(IGuitarSound sound, NoteTechniques t)
    {
        if (t.SlideTo is not null && t.UnpitchedSlideTo is not null)
            return NoteEditPlan.Refused(Codes.Malformed, "give slideTo or unpitchedSlideTo, not both");
        if ((t.SlideTo ?? t.UnpitchedSlideTo) is not { } target) return null;
        if (target == -1)
        {
            sound.SlideTo = null;
            sound.UnpitchedSlide = false;
            return null;
        }

        if (target is < 0 or > FretLimits.MaxFret || target == sound.Fret)
            return NoteEditPlan.Refused(Codes.FretRange, $"a slide to fret {target} from fret {sound.Fret} is not on the neck");
        sound.SlideTo = target;
        sound.UnpitchedSlide = t.UnpitchedSlideTo is not null;
        return null;
    }

    // A preset or a free curve spans the sustain, as the bend editor lays it; a note with no sustain has nowhere to bend.
    private static NoteEditPlan? Bend(IGuitarSound sound, FractionalPosition at, NoteTechniques t)
    {
        if (t.ClearBend == true) sound.BendValues = [];
        if (t.Bend is not null && t.BendPoints is not null) return NoteEditPlan.Refused(Codes.Malformed, "give bend or bendPoints, not both");
        if (t.Bend is null && t.BendPoints is null) return null;
        if (sound.Sustain <= FractionalPosition.Zero) return NoteEditPlan.Refused(Codes.Malformed, "a bend needs a sustain (endAt)");
        if (t.BendPoints is { } points && BadPoints(points) is { } bad) return bad;
        sound.BendValues = t.Bend is { } preset
            ? [.. BendCurvePresets.Values(preset, at, at + sound.Sustain)]
            : [.. BendCurvePresets.Values(t.BendPoints!.Select(p => (p.Slot, p.Step)), at, at + sound.Sustain)];
        return null;
    }

    // Two or more points, slots rising from 0 to 12, steps 0 to the bend editor's highest.
    private static NoteEditPlan? BadPoints(IReadOnlyList<NoteBendPoint> points)
    {
        var rising = points.Zip(points.Skip(1)).All(p => p.First.Slot < p.Second.Slot);
        return points.Count >= 2 && rising && points.All(p => p.Slot is >= 0 and <= BendCurvePresets.TimeSlotCount
                                                              && p.Step is >= 0 and <= BendCurvePresets.MaxStep)
            ? null
            : NoteEditPlan.Refused(Codes.Malformed,
                $"bendPoints are 2 or more {{slot, step}} with slots rising from 0 to {BendCurvePresets.TimeSlotCount} and steps 0 to {BendCurvePresets.MaxStep}");
    }
}
