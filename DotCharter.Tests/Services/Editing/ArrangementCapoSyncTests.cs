using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Sync;

namespace DotCharter.Tests.Services.Editing;

/// <summary>
///     #1367: copying edits between two arrangements with the same strings but a different capo. Frets are absolute
///     (a capo 2 part's fret 5 is the fifth fret of the neck, and fret 0 is the string stopped by the capo), so a
///     fretted note sounds the same pitch on the same string and fret in both and the hand sits in the same place.
///     An open string does not: it sounds at the capo, so it is skipped and counted, and a fret-hand position at or
///     below the target's capo stays behind because the target's hand cannot go there.
/// </summary>
public sealed class ArrangementCapoSyncTests
{
    [Fact]
    public void CapoTwoOntoCapoZero_CopiesTechniquesFingeringsShapesAndAnchors_AndSkipsOpenStrings()
    {
        var source = Arr("Lead", capo: 2);
        var target = Arr("Rhythm", capo: 0);

        // Beat 0: a fretted note, the same pitch in both, with techniques only the source has.
        var fretted = AddNote(source, 0, 3, 5);
        fretted.Accent = true;
        fretted.Mute = MuteType.Palm;
        var frettedTwin = AddNote(target, 0, 3, 5);

        // Beat 1: an open string, which sounds two semitones higher in the source.
        AddNote(source, 1, 2, 0).Accent = true;
        var openTwin = AddNote(target, 1, 2, 0);

        // Beat 4: a fretted chord with an authored fingering and a hand shape over it.
        var grip = Template(source, 0, (1, 5), (2, 7));
        grip.Fingers[1] = 1;
        grip.Fingers[2] = 3;
        AddChord(source, 4, (1, 5), (2, 7)).TemplateId = grip.Id;
        var chordTwin = AddChord(target, 4, (1, 5), (2, 7));
        source.Levels[0].HandShapes.Add(Shape(4, 6, grip.Id));

        // Beat 10: a chord with an open string, which sounds different and is skipped.
        AddChord(source, 10, (0, 0), (1, 5)).TemplateId = grip.Id;
        var openChordTwin = AddChord(target, 10, (0, 0), (1, 5));

        source.Levels[0].Anchors.Add(new FretAnchor(new FractionalPosition(0), 3, 4));

        Assert.Null(CopyEditsCompatibility.Check(source, target));
        var preview = ArrangementSoundSync.Preview(source, target);
        var summary = ArrangementSoundSync.Apply(source, target);

        Assert.Equal((preview.SharedSounds, preview.OpenStringsSkipped, preview.HandShapes, preview.Anchors),
            (summary.SharedSounds, summary.OpenStringsSkipped, summary.HandShapes, summary.Anchors));
        Assert.Equal((2, 2), (summary.SharedSounds, summary.OpenStringsSkipped));
        Assert.True(frettedTwin.Accent);
        Assert.Equal(MuteType.Palm, frettedTwin.Mute);
        Assert.False(openTwin.Accent);
        Assert.Equal(-1, openChordTwin.TemplateId);

        var copied = target.FindChordTemplate(chordTwin.TemplateId);
        Assert.NotNull(copied);
        Assert.Equal((5, 7), (copied!.Frets[1], copied.Frets[2]));
        Assert.Equal((1, 3), (copied.Fingers[1], copied.Fingers[2]));

        var shape = Assert.Single(target.Levels[0].HandShapes);
        Assert.Equal((new FractionalPosition(4), chordTwin.TemplateId), (shape.Position, shape.TemplateId));
        var anchor = Assert.Single(target.Levels[0].Anchors);
        Assert.Equal((new FractionalPosition(0), 3, 4), (anchor.Position, anchor.Fret, anchor.Width));
    }

    [Fact]
    public void CapoZeroOntoCapoTwo_LeavesAnAnchorTheTargetsCapoCovers_AndSkipsANoteOnTheCapo()
    {
        var source = Arr("Rhythm", capo: 0);
        var target = Arr("Lead", capo: 2);

        // Beat 0: fretted on both, but the hand sits at fret 2, which is under the target's capo.
        AddNote(source, 0, 3, 4).Accent = true;
        var low = AddNote(target, 0, 3, 4);
        source.Levels[0].Anchors.Add(new FretAnchor(new FractionalPosition(0), 2, 4));

        // Beat 2: fret 2 is a fretted note in the source and the capo itself (an open string) in the target.
        AddNote(source, 2, 1, 2).Accent = true;
        var onCapo = AddNote(target, 2, 1, 2);

        // Beat 8: fretted on both, with the hand at fret 5.
        AddNote(source, 8, 3, 7).Accent = true;
        var high = AddNote(target, 8, 3, 7);
        source.Levels[0].Anchors.Add(new FretAnchor(new FractionalPosition(8), 5, 4));

        var summary = ArrangementSoundSync.Apply(source, target);

        Assert.Equal((2, 1), (summary.SharedSounds, summary.OpenStringsSkipped));
        Assert.Equal((1, 1), (summary.Anchors, summary.AnchorsLeft));
        Assert.True(low.Accent);
        Assert.True(high.Accent);
        Assert.False(onCapo.Accent);
        var anchor = Assert.Single(target.Levels[0].Anchors);
        Assert.Equal((new FractionalPosition(8), 5), (anchor.Position, anchor.Fret));
    }

    [Fact]
    public void TheSameCapo_StillMatchesOpenStrings()
    {
        var source = Arr("Lead", capo: 2);
        var target = Arr("Rhythm", capo: 2);
        AddNote(source, 1, 2, 0).Accent = true;
        var openTwin = AddNote(target, 1, 2, 0);

        var summary = ArrangementSoundSync.Apply(source, target);

        Assert.Equal((1, 0), (summary.SharedSounds, summary.OpenStringsSkipped));
        Assert.True(openTwin.Accent);
    }

    // ---- fixtures ----------------------------------------------------------

    private static Arrangement Arr(string name, int capo)
    {
        var arrangement = new Arrangement { Name = name, ArrangementType = ArrangementType.Lead, StringCount = 6, Capo = capo };
        for (var s = 0; s < 6; s++) arrangement.TuningPitches.Add(new TuningOffset(0));
        arrangement.Levels.Add(new ChartLevel());
        return arrangement;
    }

    private static GuitarNote AddNote(Arrangement arrangement, int beat, int stringIndex, int fret)
    {
        var note = new GuitarNote { Position = new FractionalPosition(beat), StringIndex = stringIndex, Fret = fret };
        arrangement.Levels[0].Notes.Add(note);
        return note;
    }

    private static Chord AddChord(Arrangement arrangement, int beat, params (int StringIndex, int Fret)[] notes)
    {
        var chord = new Chord { Position = new FractionalPosition(beat), TemplateId = -1 };
        foreach (var (stringIndex, fret) in notes)
            chord.ChordNotes.Add(new ChordNote { StringIndex = stringIndex, Fret = fret });
        arrangement.Levels[0].Chords.Add(chord);
        return chord;
    }

    private static HandShape Shape(int start, int end, int templateId) => new()
    {
        Position = new FractionalPosition(start), EndPosition = new FractionalPosition(end), TemplateId = templateId
    };

    private static ChordTemplate Template(Arrangement arrangement, int id, params (int S, int F)[] frets)
    {
        var template = new ChordTemplate { Id = id };
        foreach (var (s, f) in frets) template.Frets[s] = f;
        arrangement.ChordTemplates.Add(template);
        return template;
    }
}
