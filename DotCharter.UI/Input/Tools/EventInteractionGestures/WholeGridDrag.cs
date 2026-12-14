using System.Globalization;
using DotCharter.Services.Editing.Maintenance;

namespace DotCharter.UI.Input.Tools.EventInteractionGestures;

/// <summary>
/// Shift+drag on a beat marker: the whole beat grid follows the
///     pointer by one offset, so no beat spacing changes. While dragging, every
///     beat is moved live and the status line reads the dragged beat's new time;
///     on release the beats go back and <see cref="ITempoMapMaintenance.MoveBeatGrid" />
///     makes the real move — the Align beat grid move, so every timed element
///     keeps its time and the whole drag is one undo step. Both the preview and
///     that move stop where the first beat reaches 0:00
///     (<see cref="BeatGridShift.LimitAtZero" />, the one shared check).
/// </summary>
public sealed class WholeGridDrag(ITempoMapMaintenance maintenance, ProjectState state,
    ILocalizationService localization)
{
    /// <summary>Moves every live beat to its original time plus the pointer's offset, cut at 0:00.</summary>
    /// <returns>The offset the preview shows.</returns>
    public double Preview(IList<BeatMarker> beats, IReadOnlyList<BeatMarker> original, int draggedIndex, double deltaMs)
    {
        var (offset, clamped) = BeatGridShift.LimitAtZero(original, deltaMs);
        for (var i = 0; i < beats.Count && i < original.Count; i++) beats[i].Time = original[i].Time + offset;

        var beatSeconds = Seconds(original[draggedIndex].Time + offset);
        state.MainDisplayMessage = clamped
            ? localization.Format("Status_BeatGridDragClamped", beatSeconds)
            : localization.Format("Status_BeatGridDragPreview", beatSeconds,
                (offset / 1000.0).ToString("+0.000;-0.000;0.000", CultureInfo.CurrentCulture));
        return offset;
    }

    /// <summary>The real move, after the live beats were put back; false when nothing moved.</summary>
    public bool Commit(double deltaMs) =>
        Math.Abs(deltaMs) >= 1e-9 && state.Show(maintenance.MoveBeatGrid(deltaMs), localization).Succeeded;

    private static string Seconds(double ms) => (ms / 1000.0).ToString("0.000", CultureInfo.CurrentCulture);
}
