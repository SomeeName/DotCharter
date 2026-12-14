using System.Windows.Input;
using DotCharter.Presentation.Dialogs;

namespace DotCharter.Presentation.Contracts.Dialogs;

/// <summary>
///     Opens <see cref="ITempoRampScreen" /> on a range of the beat grid: measures and beats as the timeline numbers them
///     (both 1-based). The editor fills it from the selection, or from the playhead's measure to the next one.
/// </summary>
public sealed record TempoRampRequest(int StartMeasure, int StartBeat, int EndMeasure, int EndBeat)
    : IDialogRequest<TempoRampRequest, ITempoRampScreen, bool>;

/// <summary>
///     Tempo map ▸ Tempo ramp: an accelerando or ritardando from a start beat to an end beat, ending at
///     <see cref="TargetBpm" />, from <see cref="StartBpm" />.
///     <see cref="IDialogScreen{TResult}.Result" /> is true once the ramp was written (one undo step).
/// </summary>
public interface ITempoRampScreen : IDialogScreen<bool>
{
    int StartMeasure { get; set; }

    int StartBeat { get; set; }

    int EndMeasure { get; set; }

    int EndBeat { get; set; }

    /// <summary>The tempo at the end beat, 1–999.</summary>
    double TargetBpm { get; set; }

    /// <summary>The tempo the ramp starts at, 1–999: the tempo already on the start beat unless the user types another.</summary>
    double StartBpm { get; set; }

    /// <summary>What Apply will do ("accel.: speeds up from 120 to 140 BPM."), or why it cannot.</summary>
    string SummaryText { get; }

    /// <summary>False when the range names no beats or ends before it starts; Apply is then disabled.</summary>
    bool CanApply { get; }

    ICommand ApplyCommand { get; }

    ICommand CancelCommand { get; }
}
