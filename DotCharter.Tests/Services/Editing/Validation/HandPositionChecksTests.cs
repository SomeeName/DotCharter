using DotCharter.Services.Editing.Validation.Rules;
using static DotCharter.Tests.Services.Editing.Validation.FhpHandFindingsTestKit;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     #1546: a hand shift on a hammer-on (D53) fires wherever the picked note sits, in the four shapes the Issues tab
///     missed. #1545: a tap outside the hand position is L05. #1547: a late shift (D128) and a one-note microshift
///     (D129, an ignorable hint) from <see cref="HandShiftTimingRule" />. One beat is 500 ms; At(b, 1) is half a beat on.
/// </summary>
public sealed class HandPositionChecksTests
{
    private static GuitarNote Add(ChartLevel level, FractionalPosition at, int fret, int stringIndex, HopoType hopo = HopoType.None)
    {
        var note = new GuitarNote { Position = at, StringIndex = stringIndex, Fret = fret, Hopo = hopo };
        level.Notes.Add(note);
        return note;
    }

    private static List<ArrangementIssue> Codes(Arrangement arrangement, string code) =>
        [.. Validate(arrangement).Where(i => i.Code == code)];

    // 26.3: picked 12, hammer-on 14, the FHP moves 12 -> 14 on the hammer-on (the FHP on 12 already holds 14).
    // 111.4: picked 9, hammer-on 11, the FHP moves 9 -> 10 on the hammer-on.
    // 125.5: picked 11, hammer-on 12, the FHP moves 11 -> 12 on the hammer-on.
    [Theory]
    [InlineData(2, 12, 14, 12, 14)]
    [InlineData(5, 9, 11, 9, 10)]
    [InlineData(2, 11, 12, 11, 12)]
    public void AShiftOnAHammerOnTheOldHandAlreadyHolds_IsD53(int stringIndex, int picked, int target, int oldFret, int newFret)
    {
        var (arrangement, level) = Chart();
        Add(level, At(0), picked, stringIndex);
        Add(level, At(0, 1), target, stringIndex, HopoType.HammerOn);
        Add(level, At(1), newFret + 1, stringIndex);
        level.Anchors.Add(new FretAnchor(At(0), oldFret, 4));
        var shift = new FretAnchor(At(0, 1), newFret, 4);
        level.Anchors.Add(shift);

        var finding = Assert.Single(Codes(arrangement, "D53"));
        Assert.Same(shift, finding.Anchor);
        Assert.Equal("Validation_AnchorOnHammerOnTarget_PreviousHolds", finding.MessageKey);

        // No move on the hammer-on: clean.
        level.Anchors.Remove(shift);
        Assert.Empty(Codes(arrangement, "D53"));
    }

    // 125.1: picked 7, hammer-ons 9 and 11, the FHP moves 7 -> 11 on the second hammer-on. The stretch needs a wider
    // FHP before it (what the charter did: 7, width 5), not a move inside the legato run.
    [Fact]
    public void AShiftForAStretchInsideALegatoRun_IsD53_AndAWideEnoughFhpIsClean()
    {
        var (arrangement, level) = Chart();
        Add(level, At(0), 7, 2);
        Add(level, At(0, 1), 9, 2, HopoType.HammerOn);
        Add(level, At(1), 11, 2, HopoType.HammerOn);
        var before = new FretAnchor(At(0), 7, 4);
        level.Anchors.Add(before);
        var shift = new FretAnchor(At(1), 11, 4);
        level.Anchors.Add(shift);

        var finding = Assert.Single(Codes(arrangement, "D53"));
        Assert.Same(shift, finding.Anchor);
        Assert.Equal("Validation_AnchorOnHammerOnTarget", finding.MessageKey);

        level.Anchors.Remove(shift);
        before.Width = 5;
        Assert.Empty(Codes(arrangement, "D53"));
    }

    [Fact]
    public void AHammerOnFromNowhere_OrAShiftOnAPickedNote_IsNotD53()
    {
        var (arrangement, level) = Chart();
        Add(level, At(0), 5, 1);
        var target = Add(level, At(0, 1), 8, 2, HopoType.HammerOn);
        level.Anchors.Add(new FretAnchor(At(0), 5, 4));
        level.Anchors.Add(new FretAnchor(At(0, 1), 7, 4));
        Assert.Empty(Codes(arrangement, "D53"));

        target.Hopo = HopoType.None;
        target.StringIndex = 1;
        Assert.Empty(Codes(arrangement, "D53"));
    }

    // Bar 14: FHP 6 width 5 (frets 6-10), the pattern taps fret 11.
    [Fact]
    public void ATapPastTheHandPosition_IsL05_AndAWideEnoughFhpIsClean()
    {
        var (arrangement, level) = Chart();
        Add(level, At(0), 10, 4);
        Add(level, At(0, 1), 6, 4, HopoType.PullOff);
        Add(level, At(1), 11, 4, HopoType.Tap);
        var anchor = new FretAnchor(At(0), 6, 5);
        level.Anchors.Add(anchor);

        var finding = Assert.Single(Codes(arrangement, "L05"));
        Assert.Equal("Validation_TapOutsideAnchorRange", finding.MessageKey);
        Assert.Equal(11, finding.Note!.Fret);

        anchor.Width = 6;
        Assert.Empty(Codes(arrangement, "L05"));
    }

    [Fact]
    public void ATapWithNoHandPosition_StillNeedsNoAnchor()
    {
        var (arrangement, level) = Chart();
        Add(level, At(0), 11, 4, HopoType.Tap);
        Assert.Empty(Codes(arrangement, "L04"));
        Assert.Empty(Codes(arrangement, "L05"));
    }

    // Bar 102: the notes from 102.1 need the new FHP on 8, which only arrives on the next note.
    [Fact]
    public void AShiftAfterTheFirstNoteThatNeedsIt_IsD128_AndANoteTheOldHandHolds_IsNot()
    {
        var (arrangement, level) = Chart();
        Add(level, At(0), 4, 1);
        Add(level, At(1), 8, 4);
        Add(level, At(1, 1), 9, 3);
        Add(level, At(2), 10, 2);
        var old = new FretAnchor(At(0), 4, 4);
        level.Anchors.Add(old);
        var late = new FretAnchor(At(1, 1), 8, 4);
        level.Anchors.Add(late);

        var finding = Assert.Single(Codes(arrangement, "D128"));
        Assert.Same(late, finding.Anchor);
        Assert.Equal(ArrangementIssueSeverity.Warning, finding.Severity);
        Assert.Equal("The fret hand position (fret 8) comes one note late: the notes from 0.500 s on already lie outside the "
                     + "hand position before it (fret 4) and need this one. Move it onto the first of them.", finding.Message);

        // The FHP on 5 holds fret 8 (its pinky): nothing comes late.
        old.Fret = 5;
        Assert.Empty(Codes(arrangement, "D128"));
    }

    // #1595, bar 2: fret 16 under the FHP on 14 slides to 18, and the FHP moves to 16 on the slide's end note. The end
    // fret belongs to the end note, so the shift is on time. A struck note outside the old FHP is still late.
    [Fact]
    public void AShiftOnASlidesEndNote_IsNotD128_WhenTheOldHandHoldsTheSlidesStart()
    {
        var (arrangement, level) = Chart();
        Add(level, At(0), 15, 4);
        var slide = Add(level, At(1), 16, 4);
        slide.SlideTo = 18;
        slide.Sustain = At(1);
        Add(level, At(2), 18, 4);
        var old = new FretAnchor(At(0), 14, 4);
        level.Anchors.Add(old);
        var shift = new FretAnchor(At(2), 16, 4);
        level.Anchors.Add(shift);

        Assert.Empty(Codes(arrangement, "D128"));

        // The slide starts on 18, which the FHP on 14 cannot hold: the hand is late.
        slide.Fret = 18;
        slide.SlideTo = 17;
        Assert.Same(shift, Assert.Single(Codes(arrangement, "D128")).Anchor);
    }

    [Fact]
    public void TheMicroshiftHint_IsOffUntilItsSwitchIsOn_AndOnlyTheHintGoes()
    {
        var (arrangement, level) = Chart();
        Add(level, At(0), 12, 2);
        Add(level, At(0, 1), 11, 3);
        Add(level, At(1), 12, 2);
        Add(level, At(2), 14, 3);
        Add(level, At(2, 1), 16, 3);
        level.Anchors.Add(new FretAnchor(At(0), 11, 4));
        level.Anchors.Add(new FretAnchor(At(1), 12, 4));
        level.Anchors.Add(new FretAnchor(At(2), 14, 4));

        Assert.Single(Codes(arrangement, "D129"));
        Assert.DoesNotContain(Validate(arrangement, microshiftOn: false), i => i.Code == "D129");
        Assert.False(new ChartingRulesConfig().FhpOneNoteMicroshift);
        Assert.False(System.Text.Json.JsonSerializer.Deserialize<ChartingRulesConfig>("{\"PhraseHasSection\":true}")!.FhpOneNoteMicroshift);
        Assert.DoesNotContain(new ArrangementValidationService(new FakeAppLogger()).Validate(arrangement, Beats), i => i.Code == "D129");
    }

    // Bar 21: FHP 11, then 12 for the one note on 12 (which 11 holds), then 14.
    [Fact]
    public void AShiftForOneNoteTheHandAlreadyHolds_IsAnIgnorableD129()
    {
        var (arrangement, level) = Chart();
        Add(level, At(0), 12, 2);
        Add(level, At(0, 1), 11, 3);
        Add(level, At(1), 12, 2);
        Add(level, At(2), 14, 3);
        Add(level, At(2, 1), 16, 3);
        level.Anchors.Add(new FretAnchor(At(0), 11, 4));
        var micro = new FretAnchor(At(1), 12, 4);
        level.Anchors.Add(micro);
        level.Anchors.Add(new FretAnchor(At(2), 14, 4));

        var finding = Assert.Single(Codes(arrangement, "D129"));
        Assert.Same(micro, finding.Anchor);
        Assert.Equal(ArrangementIssueSeverity.Warning, finding.Severity);
        Assert.True(FindingIgnores.IsIgnorable(finding));

        // A second note under the FHP on 12 that the FHP on 11 cannot hold: the move is real.
        Add(level, At(1, 1), 15, 2);
        Assert.Empty(Codes(arrangement, "D129"));
    }

    [Fact]
    public void AShiftForOneNoteNeitherNeighbourHolds_IsNotD129()
    {
        var (arrangement, level) = Chart();
        Add(level, At(0), 5, 2);
        Add(level, At(1), 12, 2);
        Add(level, At(2), 5, 2);
        level.Anchors.Add(new FretAnchor(At(0), 5, 4));
        level.Anchors.Add(new FretAnchor(At(1), 10, 4));
        level.Anchors.Add(new FretAnchor(At(2), 5, 4));
        Assert.Empty(Codes(arrangement, "D129"));
    }

    // A pitched slide moves the hand by itself: an FHP for the one slide (it picks the sliding finger, D123's fix) is no
    // microshift, even when both of its frets fit the FHP before it.
    [Fact]
    public void AnFhpForOnePitchedSlide_IsNotD129()
    {
        var (arrangement, level) = Chart();
        Add(level, At(0), 7, 1);
        level.Notes.Add(new GuitarNote { Position = At(1), StringIndex = 1, Fret = 7, SlideTo = 9, Sustain = new FractionalPosition(1) });
        Add(level, At(3), 9, 1);
        level.Anchors.Add(new FretAnchor(At(0), 7, 4));
        level.Anchors.Add(new FretAnchor(At(1), 5, 4));
        level.Anchors.Add(new FretAnchor(At(2), 7, 4));
        Assert.Empty(Codes(arrangement, "D129"));
    }

    // An octave grip slides down a fret at a time, finger 1 on both notes of each chord. The hand has to
    // follow the grip, so no FHP of the run is a microshift, though the FHP after each one holds its frets.
    [Fact]
    public void AChromaticRunOfAFingeredChordShape_IsNotD129()
    {
        var (arrangement, level) = Chart();
        var beat = 0;
        foreach (var fret in new[] { 15, 14, 13, 12, 11 })
        {
            var template = new ChordTemplate { Id = beat, Name = $"Oct{fret}" };
            template.Frets[3] = fret;
            template.Frets[5] = fret;
            template.Fingers[3] = 1;
            template.Fingers[5] = 1;
            arrangement.ChordTemplates.Add(template);
            var chord = new Chord { Position = At(beat), TemplateId = template.Id };
            chord.ChordNotes.Add(new ChordNote { StringIndex = 3, Fret = fret });
            chord.ChordNotes.Add(new ChordNote { StringIndex = 5, Fret = fret });
            level.Chords.Add(chord);
            level.Anchors.Add(new FretAnchor(At(beat), fret, 4));
            beat++;
        }

        Assert.Empty(Codes(arrangement, "D129"));
    }

    // The same run with no fingering stated: nothing ties the hand to the grip, so the FHPs the next one holds stay D129.
    [Fact]
    public void AChromaticRunOfAnUnfingeredChord_IsStillD129()
    {
        var (arrangement, level) = Chart();
        var beat = 0;
        foreach (var fret in new[] { 15, 14, 13, 12, 11 })
        {
            var chord = new Chord { Position = At(beat) };
            chord.ChordNotes.Add(new ChordNote { StringIndex = 3, Fret = fret });
            chord.ChordNotes.Add(new ChordNote { StringIndex = 5, Fret = fret });
            level.Chords.Add(chord);
            level.Anchors.Add(new FretAnchor(At(beat), fret, 4));
            beat++;
        }

        Assert.NotEmpty(Codes(arrangement, "D129"));
    }

    // The FHP moves 16 -> 17 so the bend (or the vibrato) on 19 lands on finger 3; under 16 it would be
    // finger 4. A real move, not a microshift.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnFhpThatPutsABendOrVibratoOnFinger3_IsNotD129(bool bend)
    {
        var (arrangement, level) = Chart();
        Add(level, At(0), 16, 2);
        var bent = Add(level, At(1), 19, 2);
        bent.Sustain = new FractionalPosition(1);
        if (bend) bent.BendValues.Add(new BendValue(At(1, 1), 1.0));
        else bent.Vibrato = true;
        Add(level, At(2), 14, 2);
        level.Anchors.Add(new FretAnchor(At(0), 16, 4));
        level.Anchors.Add(new FretAnchor(At(1), 17, 4));
        level.Anchors.Add(new FretAnchor(At(2), 14, 4));
        Assert.Empty(Codes(arrangement, "D129"));

        // The same note held plain: the old hand already holds it, so the move is a microshift again.
        bent.BendValues.Clear();
        bent.Vibrato = false;
        Assert.Single(Codes(arrangement, "D129"));
    }
}
