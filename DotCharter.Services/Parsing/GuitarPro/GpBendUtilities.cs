using System.Collections.ObjectModel;
using BendValue = DotCharter.Core.Domain.Guitar.BendValue;

namespace DotCharter.Services.Parsing.GuitarPro;

/// <summary>
///     Small helpers for bend-value collections shared by the note parser
///     (which seeds bends from GP's Bend/Bended properties) and the
///     post-processor (which merges bends when tying notes together).
/// </summary>
internal static class GpBendUtilities
{
    public static bool ContainsBendAtPosition(IList<BendValue> bends, FractionalPosition position)
    {
        foreach (var bend in bends)
        {
            if (bend.Position.CompareTo(position) == 0)
                return true;
        }

        return false;
    }

    public static void SortUniqueBends(ObservableCollection<BendValue> bends)
    {
        if (bends.Count <= 1) return;

        var uniqueBends = new List<BendValue>(bends.Count);
        foreach (var bend in bends)
        {
            if (!ContainsBendAtPosition(uniqueBends, bend.Position))
                uniqueBends.Add(bend);
        }

        uniqueBends.Sort((left, right) => left.Position.CompareTo(right.Position));
        bends.Clear();
        foreach (var bend in uniqueBends)
            bends.Add(bend);
    }

    public static void AddMissingBends(
        ObservableCollection<BendValue> target,
        ObservableCollection<BendValue> source)
    {
        foreach (var bend in source)
        {
            if (!ContainsBendAtPosition(target, bend.Position))
                target.Add(bend.Clone());
        }

        SortUniqueBends(target);
    }

    /// <summary>
    ///     Holds a bend across a written tie that stays two sounds (the tied half adds
    ///     vibrato, say). Guitar Pro keeps the bent pitch across a tie, so a tied sound
    ///     with no bend of its own starts and stays at the step the sound before it ends
    ///     on: a point at its start and one at its end, the same points an explicit hold
    ///     (Full to Full) imports as. Nothing changes when that step is zero.
    /// </summary>
    /// <param name="origin">The sound the tie starts on.</param>
    /// <param name="tail">The tied sound.</param>
    /// <param name="tailStart">Where the tied sound starts (a chord note has no position of its own).</param>
    public static void HoldAcrossTie(IGuitarSound origin, IGuitarSound tail, FractionalPosition tailStart)
    {
        if (tail.BendValues.Count > 0 || origin.BendValues.Count == 0) return;
        var last = origin.BendValues[0];
        foreach (var bend in origin.BendValues)
        {
            if (bend.Position.CompareTo(last.Position) > 0) last = bend;
        }

        if (last.Step <= 0) return;
        tail.BendValues.Add(new BendValue(tailStart, last.Step));
        var tailEnd = tailStart + tail.Sustain;
        if (tailEnd.CompareTo(tailStart) > 0) tail.BendValues.Add(new BendValue(tailEnd, last.Step));
    }

    /// <summary>A tied chord that stays its own chord holds each bent string at the pitch its
    /// bend ended on (<see cref="HoldAcrossTie" />). Always returns <see langword="false" />: the two
    /// chords stay apart.</summary>
    public static bool HoldAcrossChordTie(Chord current, Chord next)
    {
        foreach (var cn in current.ChordNotes)
        {
            if (!cn.LinkNext) continue;
            var nn = next.ChordNotes.FirstOrDefault(n => n.StringIndex == cn.StringIndex);
            if (nn != null && nn.Fret == cn.Fret) HoldAcrossTie(cn, nn, next.Position);
        }

        return false;
    }
}
