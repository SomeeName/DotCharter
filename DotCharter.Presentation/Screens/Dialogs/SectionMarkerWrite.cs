using DotCharter.Core.Domain.Events;
using DotCharter.Core.Domain.Primitives;
using DotCharter.Core.Domain.Project;
using DotCharter.Core.Timing;
using DotCharter.Services.Editing.Events;
using DotCharter.Services.State;
using DotCharter.Tone.Infrastructure.Configuration;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>
///     Writes a named section at one song time, as one undo step: the timeline's section popover and the Place section
///     dialog share it. It is the event dialog's own edit (<see cref="EventMarkerEdit" />), so a marker already there
///     keeps its phrase, status and events, and a nearby tone change stays on its own spot.
/// </summary>
public static class SectionMarkerWrite
{
    /// <summary>
    ///     Puts section <paramref name="key" /> at <paramref name="timeMs" /> of <paramref name="lookup" />; true when the
    ///     chart changed. <paramref name="position" /> is the exact grid spot, when known: milliseconds round a quintuplet.
    /// </summary>
    public static bool Write(ChartEditDialogServices edit, IEventEditingService events, Arrangement? lookup, double timeMs, string key,
        FractionalPosition? position = null)
    {
        ArgumentNullException.ThrowIfNull(edit);
        ArgumentNullException.ThrowIfNull(events);
        var editor = edit.Editor;
        var beats = editor.Beats;
        var at = position ?? TimelineMath.PositionFromMs(timeMs, beats);
        var existing = lookup == null ? null : EventMarkerEdit.EventAt(lookup, timeMs, beats);
        var tone = lookup == null ? null : EventMarkerEdit.NearestTone(lookup.ToneChanges, timeMs, beats);
        var spots = new MarkerSpots(at, timeMs, tone?.Position ?? at, tone?.Position.GetPositionMs(beats) ?? timeMs);

        var phrase = existing == null || string.IsNullOrWhiteSpace(existing.Phrase) || existing.Phrase == existing.Section
            ? key
            : existing.Phrase;
        var solo = !string.IsNullOrWhiteSpace(phrase) && lookup != null &&
                   lookup.PhraseInfos.TryGetValue(phrase, out var info) && info.Solo;
        var fields = new EventMarkerFields(key, phrase, existing?.Status ?? SectionStatus.None,
            existing?.Events ?? events.LastEvents, solo, tone?.ToneName ?? "");

        // A new marker also goes on the arrangements the last one was placed on; a rename touches only this one.
        var remembered = existing == null ? events.LastArrangementNames.ToHashSet(StringComparer.Ordinal) : [];
        var targets = (edit.State.ActiveProject?.Arrangements ?? [])
            .Where(a => ReferenceEquals(a, lookup) || remembered.Contains(a.Name)).ToList();
        if (targets.Count == 0 && lookup != null) targets.Add(lookup);

        var actions = new List<IChartAction>();
        foreach (var arrangement in targets)
            EventMarkerEdit.AppendActions(arrangement, spots, beats, fields, actions);

        events.RememberLastMarker(key, phrase);
        events.RememberLastTargets(fields.Events, targets.Select(t => t.Name));
        if (actions.Count == 0 || !edit.History.Do(new CompositeAction(actions) { LabelKey = "History_EditEvents" })) return false;
        editor.RequestRedraw();
        edit.Logger.Info(AppLogCategory.Events,
            $"Section written at {timeMs:0.###} ms. Section='{key}', phrase='{phrase}', actions={actions.Count}.");
        return true;
    }
}
