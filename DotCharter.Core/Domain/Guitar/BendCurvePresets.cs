using DotCharter.Core.Domain.Primitives;

namespace DotCharter.Core.Domain.Guitar;

/// <summary>The seven standard Guitar Pro bend shapes the bend editor's preset buttons seed.</summary>
public enum BendCurvePreset
{
    /// <summary>Bend up a whole step and hold.</summary>
    Bend,

    /// <summary>Start a whole step up and release.</summary>
    Release,

    /// <summary>Bend up a whole step, hold, release.</summary>
    BendRelease,

    /// <summary>Hold a whole step bend over the whole note.</summary>
    Hold,

    /// <summary>A whole step prebend held over the note.</summary>
    Prebend,

    /// <summary>A whole step prebend, then up another half step.</summary>
    PrebendBend,

    /// <summary>A whole step prebend released to the fret.</summary>
    PrebendRelease
}

/// <summary>
///     The control points of each <see cref="BendCurvePreset" /> on the bend editor's grid of
///     <see cref="TimeSlotCount" /> slots over the note's sustain, with steps in semitones (2 is a whole step). The bend
///     editor's preset buttons and the MCP note steps both read this table, so a preset is the same shape either way.
/// </summary>
public static class BendCurvePresets
{
    /// <summary>The slots one sustain is split into (Guitar Pro's 12-slot grid).</summary>
    public const int TimeSlotCount = 12;

    /// <summary>The highest bend the bend editor draws, in half steps (three whole steps).</summary>
    public const double MaxStep = 6.0;

    /// <summary>The (slot, step) points of <paramref name="preset" />, in slot order.</summary>
    public static IReadOnlyList<(int Slot, double Step)> Points(BendCurvePreset preset) => preset switch
    {
        BendCurvePreset.Bend => [(0, 0), (3, 2.0), (12, 2.0)],
        BendCurvePreset.Release => [(0, 2.0), (9, 0), (12, 0)],
        BendCurvePreset.BendRelease => [(0, 0), (4, 2.0), (8, 2.0), (12, 0)],
        BendCurvePreset.Hold or BendCurvePreset.Prebend => [(0, 2.0), (12, 2.0)],
        BendCurvePreset.PrebendBend => [(0, 2.0), (5, 3.0), (12, 3.0)],
        _ => [(0, 2.0), (10, 0), (12, 0)]
    };

    /// <summary>
    ///     The bend values of <paramref name="preset" /> over a sound from <paramref name="start" /> to
    ///     <paramref name="end" />, each slot at <c>start + (end - start) * slot / 12</c>, as the bend editor commits them.
    /// </summary>
    public static List<BendValue> Values(BendCurvePreset preset, FractionalPosition start, FractionalPosition end) =>
        Values(Points(preset), start, end);

    /// <summary>
    ///     The bend values of free (slot, step) <paramref name="points" /> over a sound from <paramref name="start" /> to
    ///     <paramref name="end" />, each slot placed as <see cref="Values(BendCurvePreset, FractionalPosition, FractionalPosition)" />
    ///     places a preset's.
    /// </summary>
    public static List<BendValue> Values(IEnumerable<(int Slot, double Step)> points, FractionalPosition start, FractionalPosition end)
    {
        var delta = end - start;
        return
        [
            .. points.Select(p => new BendValue(p.Slot <= 0 ? start
                : p.Slot >= TimeSlotCount ? end
                : start + delta * new Fraction(p.Slot, TimeSlotCount), p.Step))
        ];
    }
}
