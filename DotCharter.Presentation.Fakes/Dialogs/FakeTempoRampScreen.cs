using System.Windows.Input;
using DotCharter.Presentation.Contracts.Dialogs;

namespace DotCharter.Presentation.Fakes.Dialogs;

/// <summary>A services-free <see cref="ITempoRampScreen" />; Apply answers true, Cancel false.</summary>
public sealed class FakeTempoRampScreen : FakeDialog<bool>, ITempoRampScreen
{
    private FakeTempoRampScreen(int startMeasure, int startBeat, int endMeasure, int endBeat, double targetBpm,
        double startBpm, string summaryText, bool canApply)
    {
        StartMeasure = startMeasure;
        StartBeat = startBeat;
        EndMeasure = endMeasure;
        EndBeat = endBeat;
        TargetBpm = targetBpm;
        StartBpm = startBpm;
        SummaryText = summaryText;
        CanApply = canApply;
        ApplyCommand = canApply ? Answer(true) : Disabled();
        CancelCommand = Answer(false);
    }

    public static IReadOnlyList<FakeVariant<ITempoRampScreen>> Variants { get; } =
    [
        new(FakeVariantNames.Default, Default),
        new(FakeVariantNames.Empty, Empty),
        new(FakeVariantNames.LongText, LongText)
    ];

    /// <summary>"accel. from M79 to M82, ending at 140 BPM".</summary>
    public static FakeTempoRampScreen Default() =>
        new(79, 1, 82, 1, 140, 120, "accel.: speeds up from 120 to 140 BPM.", true);

    /// <summary>A range that names no beat: Apply is disabled and the summary says why.</summary>
    public static FakeTempoRampScreen Empty() =>
        new(1, 1, 1, 1, 120, 120, "The end must come after the start.", false);

    /// <summary>The widest values the inputs take and the longest summary.</summary>
    public static FakeTempoRampScreen LongText() =>
        new(9999, 32, 9999, 32, 123.456, 987.654, "rit.: slows down from 987.654 to 123.456 BPM.", true);

    public int StartMeasure { get; set; }

    public int StartBeat { get; set; }

    public int EndMeasure { get; set; }

    public int EndBeat { get; set; }

    public double TargetBpm { get; set; }

    public double StartBpm { get; set; }

    public string SummaryText { get; }

    public bool CanApply { get; }

    public ICommand ApplyCommand { get; }

    public ICommand CancelCommand { get; }
}
