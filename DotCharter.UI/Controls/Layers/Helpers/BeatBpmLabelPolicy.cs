namespace DotCharter.UI.Controls.Layers.Helpers;

/// <summary>
///     The small tempo labels in the bar row: one on every beat whose tempo differs from the beat before it,
///     like EOF, so a ramp or a beat-level tempo edit reads beat by beat. A label on a bar line would say what the
///     measure pill already says, so only beats inside a measure get one. The pills always win: a label that would touch
///     a pill, the sticky pill or the label before it is left out, so at a wide zoom the row falls back to the pills.
///     Pure, so the placement is tested without a GPU (<c>UI/Rendering/BeatBpmLabelPolicyTests</c>).
/// </summary>
public static class BeatBpmLabelPolicy
{
    /// <summary>A label starts this far right of its beat line.</summary>
    public const double LabelLeftOffsetPx = 3.0;

    /// <summary>Clear space kept between a label and anything beside it.</summary>
    public const double MinLabelGapPx = 4.0;

    /// <summary>True when the beat after <paramref name="previousBpm" /> gets a label: it is not a bar line and its
    /// tempo is a real change (<see cref="MeasurePillPolicy.BpmDiffers" />).</summary>
    public static bool IsLabelled(double previousBpm, double bpm, bool isMeasure) =>
        !isMeasure && MeasurePillPolicy.BpmDiffers(previousBpm, bpm);

    /// <summary>One beat in view whose tempo changes.</summary>
    /// <param name="BeatIndex">The beat's index in the frame's beats.</param>
    /// <param name="X">The beat line's screen x.</param>
    public readonly record struct BeatSlot(int BeatIndex, double X);

    /// <summary>One label to draw, for <see cref="BeatSlot" /> number <see cref="Slot" />.</summary>
    public readonly record struct PlannedLabel(int Slot, double Left, double Width);

    /// <summary>The width of slot <paramref name="slot" />'s label.</summary>
    public delegate double LabelWidth(int slot);

    /// <summary>
    ///     Which labels fit. Left to right, a label is placed when it clears the label before it, everything up to
    ///     <paramref name="blockedUntil" /> (the sticky pill's right edge) and every pill in <paramref name="pills" />
    ///     (sorted by left edge, as <see cref="MeasurePillPolicy.Plan" /> leaves them), each by
    ///     <see cref="MinLabelGapPx" />. <paramref name="placed" /> is cleared and refilled; the caller owns it so a
    ///     frame allocates nothing.
    /// </summary>
    public static void Plan(IReadOnlyList<BeatSlot> slots, LabelWidth width,
        IReadOnlyList<MeasurePillPolicy.PlannedPill> pills, double blockedUntil, List<PlannedLabel> placed)
    {
        placed.Clear();
        var freeFrom = blockedUntil + MinLabelGapPx;
        var p = 0;
        for (var i = 0; i < slots.Count; i++)
        {
            var left = slots[i].X + LabelLeftOffsetPx;
            if (left < freeFrom) continue;
            var w = width(i);
            var right = left + w;
            while (p < pills.Count && pills[p].Left + pills[p].Width + MinLabelGapPx <= left) p++;
            if (p < pills.Count && pills[p].Left < right + MinLabelGapPx) continue;
            placed.Add(new PlannedLabel(i, left, w));
            freeFrom = right + MinLabelGapPx;
        }
    }
}
