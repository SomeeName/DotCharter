using DotCharter.Rendering.Data;

namespace DotCharter.Tests.Core.Utilities;

/// <summary>
///     #1088: a bass with an extra LOW string colours like a 7-string guitar. Its low B takes the
///     7th-string grey and E stays red, A yellow, D blue, G orange; a 6-string bass's high C takes
///     slot 4. 4-string basses, E-A-D-G-B 5-strings and every guitar keep their colours.
/// </summary>
public sealed class LowBBassColorSlotsTests
{
    private const int Grey = StringColorSlots.SeventhStringSlot;

    private static int[] Row(StringColorLayout layout) =>
        [.. Enumerable.Range(0, layout.StringCount).Select(i => StringColorSlots.For(i, layout))];

    private static Arrangement Arr(ArrangementType type, string[] tuning, params int[] offsets)
    {
        var arrangement = new Arrangement { ArrangementType = type, StringCount = tuning.Length, Tuning = tuning };
        foreach (var step in offsets) arrangement.TuningPitches.Add(new TuningOffset(step));
        return arrangement;
    }

    [Fact]
    public void FourStringBass_IsUnchanged() =>
        Assert.Equal([0, 1, 2, 3], Row(StringColorLayout.Of(Arr(ArrangementType.Bass, ["E", "A", "D", "G"], 0, 0, 0, 0))));

    [Fact]
    public void FourStringBass_TunedDownToC_IsUnchanged() =>
        Assert.Equal([0, 1, 2, 3], Row(StringColorLayout.Of(Arr(ArrangementType.Bass, ["C", "F", "A#", "D#"], -4, -4, -4, -4))));

    [Fact]
    public void EadgbFiveStringBass_IsUnchanged() =>
        Assert.Equal([0, 1, 2, 3, 4], Row(StringColorLayout.Of(Arr(ArrangementType.Bass, ["E", "A", "D", "G", "B"]))));

    [Fact]
    public void EadgbFiveStringBass_AWholeStepDown_IsUnchanged() =>
        Assert.Equal([0, 1, 2, 3, 4],
            Row(StringColorLayout.Of(Arr(ArrangementType.Bass, ["D", "G", "C", "F", "A"], -2, -2, -2, -2, -2))));

    [Fact]
    public void LowBFiveStringBass_LowBIsGrey_AndEIsRed() =>
        Assert.Equal([Grey, 0, 1, 2, 3],
            Row(StringColorLayout.Of(Arr(ArrangementType.Bass, ["B", "E", "A", "D", "G"], -5, -5, -5, -5, -4))));

    [Fact]
    public void LowBSixStringBass_LowBIsGrey_AndHighCIsSlotFour() =>
        Assert.Equal([Grey, 0, 1, 2, 3, 4],
            Row(StringColorLayout.Of(Arr(ArrangementType.Bass, ["B", "E", "A", "D", "G", "C"], -5, -5, -5, -5, -4, -4))));

    [Fact]
    public void LowBFiveStringBass_DroppedToA_StillHasItsLowStringGrey() =>
        Assert.Equal([Grey, 0, 1, 2, 3],
            Row(StringColorLayout.Of(Arr(ArrangementType.Bass, ["A", "E", "A", "D", "G"], -7, -5, -5, -5, -4))));

    [Theory]
    [InlineData(6, new[] { 0, 1, 2, 3, 4, 5 })]
    [InlineData(7, new[] { Grey, 0, 1, 2, 3, 4, 5 })]
    [InlineData(8, new[] { StringColorSlots.EighthStringSlot, Grey, 0, 1, 2, 3, 4, 5 })]
    public void Guitars_AreUnchanged_EvenWithALowFirstString(int stringCount, int[] expected)
    {
        var tuning = Enumerable.Repeat("E", stringCount).ToArray();
        var offsets = new int[stringCount];
        offsets[0] = -5;
        Assert.Equal(expected, Row(StringColorLayout.Of(Arr(ArrangementType.Lead, tuning, offsets))));
        Assert.Equal(expected, Row(StringColorLayout.Standard(stringCount)));
    }

    [Fact]
    public void NoArrangement_ReadsAsASixString() =>
        Assert.Equal([0, 1, 2, 3, 4, 5], Row(StringColorLayout.Of(null)));

    /// <summary>The highway reads the layout from the snapshot it builds from the arrangement.</summary>
    [Fact]
    public void Highway_LowBBass_ColoursLowBGrey_AndERed_ThroughTheSnapshot()
    {
        var bass = Arr(ArrangementType.Bass, ["B", "E", "A", "D", "G"], -5, -5, -5, -5, -4);
        var snapshot = new FrameSnapshot();
        var beats = Enumerable.Range(0, 8).Select(i => new BeatMarker { Time = i * 500, Bpm = 120 }).ToList();
        FrameSnapshot.BuildSnapshot(0, 2000, 0, snapshot,
            new SnapshotUpdateContext { Arrangement = bass, ActiveBeats = beats }, []);

        Assert.Equal(1, snapshot.StringColors.StringsBelowLowE);
        Assert.Equal(FretboardConstants.StringColors[Grey], FretboardConstants.StringColorFor(0, snapshot.StringColors));
        Assert.Equal(FretboardConstants.StringColors[0], FretboardConstants.StringColorFor(1, snapshot.StringColors));
        Assert.Equal(FretboardConstants.StringColors[3], FretboardConstants.StringColorFor(4, snapshot.StringColors));
    }
}
