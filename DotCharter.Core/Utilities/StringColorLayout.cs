using DotCharter.Core.Domain.Project;

namespace DotCharter.Core.Utilities;

/// <summary>
///     What <see cref="StringColorSlots.For" /> needs to know about an instrument: how many
///     strings it has and how many of them sit BELOW the low E (those take the extra-string
///     greys, so the low E stays red). Build it once per arrangement or tuning change
///     (<see cref="Of" />), never per note.
/// </summary>
public readonly record struct StringColorLayout
{
    // A bass's lowest string counts as an extra low string when it sounds at C1 or lower:
    // four or more semitones under the low E. A B-E-A-D-G bass sits five under; an
    // E-A-D-G-B bass tuned down a whole step (D) stays a normal low E.
    private const int ExtraLowStringThreshold = -4;

    private const int StandardStrings = 6;

    private StringColorLayout(int stringCount, int stringsBelowLowE)
    {
        StringCount = stringCount;
        StringsBelowLowE = stringsBelowLowE;
    }

    /// <summary>Strings on the instrument (at least one).</summary>
    public int StringCount { get; }

    /// <summary>Strings under the low E, counted from string 0. They take the 7th/8th-string greys.</summary>
    public int StringsBelowLowE { get; }

    /// <summary>
    ///     The layout from the string count alone, as <see cref="StandardOpenStrings" /> reads it:
    ///     up to six strings nothing sits below the low E, and every string past six is an extra
    ///     LOW string (a 7-string's B, an 8-string's F# and B). A count of zero or less reads as six.
    /// </summary>
    public static StringColorLayout Standard(int stringCount)
    {
        if (stringCount <= 0) stringCount = StandardOpenStrings.DefaultStringCount;
        return new StringColorLayout(stringCount, Math.Max(0, stringCount - StandardStrings));
    }

    /// <summary>
    ///     THE rule for an extra low string on a bass. Guitars, 4-string basses and basses of
    ///     seven or more strings follow <see cref="Standard" />. A 5- or 6-string bass whose
    ///     lowest string sounds at C1 or lower (a B-E-A-D-G or B-E-A-D-G-C bass) has that string
    ///     below its low E, so it gets the 7th-string grey and E keeps red. An E-A-D-G-B bass
    ///     keeps the standard colours. <paramref name="lowestStringOffset" /> is string 0's tuning
    ///     offset in semitones against <see cref="StandardOpenStrings" />.
    /// </summary>
    public static StringColorLayout FromTuning(int stringCount, bool isBass, int lowestStringOffset)
    {
        var standard = Standard(stringCount);
        if (!isBass || standard.StringCount is < 5 or > StandardStrings) return standard;

        var lowest = StandardOpenStrings.SemitonesAboveLowE(standard.StringCount, 0) + lowestStringOffset;
        return lowest <= ExtraLowStringThreshold ? new StringColorLayout(standard.StringCount, 1) : standard;
    }

    /// <summary>
    ///     The layout of <paramref name="arrangement" />'s instrument: its string count (the tuning's
    ///     length, six when none) and its tuning offsets. No arrangement reads as a 6-string.
    /// </summary>
    public static StringColorLayout Of(Arrangement? arrangement)
    {
        if (arrangement is null) return Standard(StandardOpenStrings.DefaultStringCount);
        var count = arrangement.Tuning is { Length: > 0 } tuning ? tuning.Length : StandardOpenStrings.DefaultStringCount;
        var pitches = arrangement.TuningPitches;
        var lowestOffset = pitches.Count > 0 ? pitches[0].Step : 0;
        return FromTuning(count, arrangement.ArrangementType == ArrangementType.Bass, lowestOffset);
    }
}
