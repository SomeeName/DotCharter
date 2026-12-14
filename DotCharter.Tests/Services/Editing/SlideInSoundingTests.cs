using DotCharter.Services.Editing;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.Tests.Services.Editing;

/// <summary>
///     #1423: <see cref="RocksmithSlideIns.Sounding" />, what the synth plays and the 3D preview draws, never touches the
///     chart; and the Selection page's Slide-in choice writes the mark on notes and on every chord string.
/// </summary>
public sealed class SlideInSoundingTests
{
    [Fact]
    public void Sounding_WithoutMarks_ReturnsTheSameLists()
    {
        IList<GuitarNote> notes = [new GuitarNote { Position = new FractionalPosition(1), Fret = 5 }];
        IList<Chord> chords = [];
        IList<HandShape> shapes = [];

        var level = RocksmithSlideIns.Sounding(notes, chords, shapes, capo: 0);

        Assert.Same(notes, level.Notes);
        Assert.Same(chords, level.Chords);
        Assert.Same(shapes, level.HandShapes);
    }

    [Fact]
    public void Sounding_MovesACopyOfTheMarkedChordAndItsHandShape_AndLeavesTheChartAlone()
    {
        var chord = new Chord { Position = new FractionalPosition(2), TemplateId = 3 };
        chord.ChordNotes.Add(new ChordNote { StringIndex = 0, Fret = 5, Sustain = new FractionalPosition(1), SlideIn = SlideInDirection.FromBelow });
        chord.ChordNotes.Add(new ChordNote { StringIndex = 1, Fret = 0, Sustain = new FractionalPosition(1) });
        var shape = new HandShape { Position = new FractionalPosition(2), EndPosition = new FractionalPosition(3), TemplateId = 3 };
        var plain = new GuitarNote { Position = new FractionalPosition(5), Fret = 4 };

        var level = RocksmithSlideIns.Sounding([plain], [chord], [shape], capo: 0);

        var lead = new FractionalPosition(0, RocksmithSlideIns.LeadIn);
        var start = Assert.Single(level.Notes, n => n.Position == new FractionalPosition(2));
        Assert.Equal((0, 3, 5, true), (start.StringIndex, start.Fret, start.SlideTo!.Value, start.LinkNext));
        Assert.Contains(plain, level.Notes);
        var moved = Assert.Single(level.Chords);
        Assert.NotSame(chord, moved);
        Assert.Equal(new FractionalPosition(2) + lead, moved.Position);
        Assert.All(moved.ChordNotes, n => Assert.Equal(SlideInDirection.None, n.SlideIn));
        Assert.Equal(new FractionalPosition(2) + lead, Assert.Single(level.HandShapes).Position);

        Assert.Equal(new FractionalPosition(2), chord.Position);
        Assert.Equal(SlideInDirection.FromBelow, chord.ChordNotes[0].SlideIn);
        Assert.Equal(new FractionalPosition(2), shape.Position);
    }

    [Fact]
    public void SelectionPage_SlideIn_WritesNotesAndEveryChordString_AndKeepLeavesThem()
    {
        var note = new GuitarNote { Fret = 5 };
        var chord = new Chord();
        chord.ChordNotes.Add(new ChordNote { StringIndex = 0, Fret = 3 });
        chord.ChordNotes.Add(new ChordNote { StringIndex = 1, Fret = 2 });

        StagedBulk.NoteWrite(BulkDraft.None with { Sustain = new FractionalPosition(1) }, 0)(note);
        Assert.Equal(SlideInDirection.None, note.SlideIn);
        Assert.False(StagedBulk.Lands(BulkDraft.None, note, 0, StringEditMask.Empty));

        var above = BulkDraft.None with { SlideIn = SlideInDirection.FromAbove };
        Assert.False(above.IsEmpty);
        Assert.True(StagedBulk.Lands(above, chord, 0, StringEditMask.Empty));
        StagedBulk.NoteWrite(above, 0)(note);
        StagedBulk.ChordWrite(above, 0, StringEditMask.Empty)(chord);

        Assert.Equal(SlideInDirection.FromAbove, note.SlideIn);
        Assert.All(chord.ChordNotes, n => Assert.Equal(SlideInDirection.FromAbove, n.SlideIn));
    }
}
