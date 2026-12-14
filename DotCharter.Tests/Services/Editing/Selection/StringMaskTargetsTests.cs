using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Selection;

namespace DotCharter.Tests.Services.Editing.Selection;

/// <summary>The two mask questions the inspector asks besides <c>MaskedChordNotes</c>
/// (that one is covered by <c>InspectorStringMaskTests</c>).</summary>
public sealed class StringMaskTargetsTests
{
    private static List<ChordNote> Chord(params int[] strings) =>
        strings.Select(s => new ChordNote { StringIndex = s, Fret = 5 }).ToList();

    [Fact]
    public void ExplicitStrings_AreTheChordStringsTheMaskNames()
    {
        var strings = StringMaskTargets.ExplicitStrings(Chord(0, 1, 2, 3), StringEditMask.FromStrings(1, 3, 5));
        Assert.Equal([1, 3], strings);
    }

    /// <summary>An empty mask names no string explicitly (it means "all"), and a mask that
    /// names none of the chord's strings answers empty, never the whole chord.</summary>
    [Fact]
    public void ExplicitStrings_AreEmptyForAnEmptyMaskAndForAMaskOffTheChord()
    {
        Assert.Empty(StringMaskTargets.ExplicitStrings(Chord(0, 1, 2), StringEditMask.Empty));
        Assert.Empty(StringMaskTargets.ExplicitStrings(Chord(0, 1, 2), StringEditMask.FromStrings(5)));
    }

    [Fact]
    public void Excludes_OnlyWhenASetMaskLeavesTheStringOut()
    {
        Assert.False(StringMaskTargets.Excludes(StringEditMask.Empty, 3));
        Assert.False(StringMaskTargets.Excludes(StringEditMask.FromStrings(3), 3));
        Assert.True(StringMaskTargets.Excludes(StringEditMask.FromStrings(2), 3));
    }
}
