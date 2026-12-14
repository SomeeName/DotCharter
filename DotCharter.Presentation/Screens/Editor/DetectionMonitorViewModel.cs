// DetectionMonitorViewModel: the Live Play detection monitor's lists - the capped log, the per-string confidence strip and the recently missed sounds.

using System.Collections.ObjectModel;
using DotCharter.Core.Domain.Project;
using DotCharter.Core.Fretboard;
using DotCharter.Localization;
using DotCharter.Services.Audio.LivePlay;

namespace DotCharter.Presentation.Screens.Editor;

/// <summary>
///     What the detection monitor and the mistake replay show. UI-thread only: the worker's
///     tick snapshot reaches it through <see cref="Apply" />, which keeps both lists capped.
/// </summary>
public sealed class DetectionMonitorViewModel
{
    public DetectionMonitorViewModel(ILocalizationService localization) =>
        StringConfidence = new LiveStringConfidenceViewModel(localization);

    /// <summary>Detection monitor lines, newest first.</summary>
    public ObservableCollection<LiveDetectionEntry> DetectionLog { get; } = [];

    /// <summary>The per-string confidence strip.</summary>
    public LiveStringConfidenceViewModel StringConfidence { get; }

    /// <summary>Mistake replay: the sounds missed in the last loop pass (or
    /// the most recent misses in free play), as "[mm:ss] label" lines.</summary>
    public ObservableCollection<string> MissedRecently { get; } = [];

    /// <summary>Applies the monitor part of a worker tick snapshot. The log and the strip
    /// only while the monitor shows; the missed list always.</summary>
    public void Apply(LivePlayTickUiState ui, bool monitorVisible, Arrangement? arrangement)
    {
        if (ui.MissReset is { } reset)
        {
            MissedRecently.Clear();
            foreach (var line in reset) MissedRecently.Add(line);
        }

        if (ui.MissLines is { } misses)
        {
            foreach (var line in misses)
            {
                MissedRecently.Insert(0, line);
                while (MissedRecently.Count > LivePlayTickWorker.MissListCap) MissedRecently.RemoveAt(MissedRecently.Count - 1);
            }
        }

        if (!monitorVisible) return;

        if (ui.LogLines is { } lines)
        {
            foreach (var entry in lines)
            {
                DetectionLog.Insert(0, entry);
                while (DetectionLog.Count > LivePlayTickWorker.DetectionLogCap) DetectionLog.RemoveAt(DetectionLog.Count - 1);
            }
        }

        if (ui.StringConfidence is { } readings)
        {
            StringConfidence.Apply(readings, LiveStringConfidenceViewModel.LabelsFor(arrangement),
                StringColorLayout.Of(arrangement));
        }
    }
}
