using DotCharter.Services.Editing;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     #1422: the Selection page's Staccato value works like Accent. It reads on, off or mixed
///     across the selection, and Apply writes it on notes and on the whole chord.
/// </summary>
public sealed class StagedBulkStaccatoTests
{
    private static Chord TwoStringChord()
    {
        var c = new Chord();
        c.ChordNotes.Add(new ChordNote { StringIndex = 0, Fret = 3 });
        c.ChordNotes.Add(new ChordNote { StringIndex = 1, Fret = 2 });
        return c;
    }

    [Fact]
    public void Read_IsOnOffOrMixed_AcrossNotesAndChords()
    {
        var marked = new GuitarNote { Staccato = true };
        var plain = new GuitarNote();
        var chord = TwoStringChord();

        Assert.True(StagedBulk.Read(marked, BulkFlag.Staccato));
        Assert.False(StagedBulk.Read(chord, BulkFlag.Staccato));
        Assert.Null(StagedBulk.Read([marked, plain], BulkFlag.Staccato));
        chord.Staccato = true;
        Assert.True(StagedBulk.Read([marked, chord], BulkFlag.Staccato));
    }

    [Fact]
    public void Apply_WritesTheNoteAndTheWholeChord_AndKeepLeavesThem()
    {
        var note = new GuitarNote();
        var chord = TwoStringChord();
        var on = BulkDraft.None with { Flags = new Dictionary<BulkFlag, bool> { [BulkFlag.Staccato] = true } };

        StagedBulk.NoteWrite(BulkDraft.None with { Sustain = new FractionalPosition(1) }, 0)(note);
        Assert.False(note.Staccato);

        StagedBulk.NoteWrite(on, 0)(note);
        StagedBulk.ChordWrite(on, 0, StringEditMask.Empty)(chord);
        Assert.True(note.Staccato);
        Assert.True(chord.Staccato);
        Assert.All(chord.ChordNotes, n => Assert.False(n.Staccato));
        Assert.False(note.Accent);
        Assert.False(chord.Accent);
    }
}
