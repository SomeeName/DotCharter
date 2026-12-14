using DotCharter.Services.Editing.Selection;

namespace DotCharter.Tests.Services.Editing.Selection;

/// <summary>"Apply current values to all": a flag with a value is written, a mixed (null) one is left alone.</summary>
public sealed class FlagAgreementApplyTests
{
    [Fact]
    public void NoteFlags_WriteTheSetFlagsAndSkipTheMixedOnes()
    {
        var note = new GuitarNote { Accent = false, LinkNext = true, Ignore = true, Tremolo = false, VibratoStrength = 80 };

        new NoteFlagAgreement(Accent: true, Vibrato: false, LinkNext: null, PassOtherNotes: true,
            Ignore: null, Tremolo: true, UnpitchedSlide: null).ApplyTo(note);

        Assert.True(note.Accent);
        Assert.True(note.PassOtherNotes);
        Assert.True(note.Tremolo);
        // Mixed: untouched.
        Assert.True(note.LinkNext);
        Assert.True(note.Ignore);
        // Vibrato goes through SoundVibrato: clearing the flag clears the depth.
        Assert.False(note.Vibrato);
        Assert.Equal(0, note.VibratoStrength);
    }

    [Fact]
    public void ChordFlags_WriteTheSetFlagsAndSkipTheMixedOnes()
    {
        var chord = new Chord { Accent = false, SplitIntoNotes = true, PassOtherNotes = false };

        new ChordFlagAgreement(Accent: true, SplitIntoNotes: null, ForceNoNotes: true,
            PassOtherNotes: null, Ignore: true).ApplyTo(chord);

        Assert.True(chord.Accent);
        Assert.True(chord.ForceNoNotes);
        Assert.True(chord.Ignore);
        Assert.True(chord.SplitIntoNotes);
        Assert.False(chord.PassOtherNotes);
    }

    [Fact]
    public void TriState_IsTheSharedValueOrNull()
    {
        Assert.True(TriState.AllSame([1, 2], _ => true));
        Assert.Null(TriState.AllSame([1, 2], i => i == 1));
        Assert.Null(TriState.AllSame(Array.Empty<int>(), _ => true));
    }
}
