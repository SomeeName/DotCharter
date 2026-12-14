namespace DotCharter.Services.Editing.Tempo;

/// <summary>
///     What the Beat dialog's Save does to the grid, shared with the MCP setBeat step: a time signature runs from the beat
///     to the next beat whose old signature differs and re-flags the bar lines there; a new tempo (or a changed anchor)
///     re-times the beats from the tempo map, through <see cref="TempoLaneEdit" /> (the tempo lane's edit: up to the next
///     tempo point, constant or gliding, anchors held, optionally keeping later beats in place); clearing an anchor puts the beat back on the grid its predecessor
///     implies. It works on a copy of the beats, beside the beats as they were.
/// </summary>
public static class BeatPropertiesEdit
{
    /// <summary>Writes the beat's new properties into <paramref name="newBeats" />; true when the beats after it were re-timed.</summary>
    public static bool Apply(IReadOnlyList<BeatMarker> oldBeats, IList<BeatMarker> newBeats, int index, BeatProperties properties,
        ITempoService tempo)
    {
        ArgumentNullException.ThrowIfNull(tempo);
        var target = oldBeats[index];
        var signatureChanged = target.NoteDenominator != properties.NoteDenominator || target.BeatsInMeasure != properties.BeatsInMeasure;
        var bpmChanged = Math.Abs(target.Bpm - properties.Bpm) > 0.001;
        var anchorChanged = target.IsAnchor != properties.IsAnchor;
        var oldTransition = TempoPoints.TransitionAt(oldBeats, index);
        var transition = properties.Transition ?? oldTransition;
        var transitionChanged = transition != oldTransition;

        var sectionEnd = newBeats.Count;
        for (var i = index + 1; i < newBeats.Count; i++)
        {
            if (oldBeats[i].BeatsInMeasure != target.BeatsInMeasure || oldBeats[i].NoteDenominator != target.NoteDenominator)
            {
                sectionEnd = i;
                break;
            }
        }

        for (var i = index; i < sectionEnd; i++)
        {
            newBeats[i].BeatsInMeasure = properties.BeatsInMeasure;
            newBeats[i].NoteDenominator = properties.NoteDenominator;
            if (signatureChanged) newBeats[i].IsMeasure = (i - index) % Math.Max(1, properties.BeatsInMeasure) == 0;
        }

        newBeats[index].IsAnchor = properties.IsAnchor;

        // Clearing the anchor hands this beat's time back to the tempo map, so it lands on the grid its predecessor
        // implies: the one case where the edited beat MOVES. RecalculateBeatTimes only walks forward, so it cannot say this.
        if (anchorChanged && !properties.IsAnchor) tempo.RetimeBeatFromTempo(newBeats, index);

        var tempoEdited = (bpmChanged || transitionChanged) &&
                          TempoLaneEdit.SetTempo(newBeats, index, properties.Bpm, transition, properties.KeepLaterBeats);
        if (tempoEdited) return true;
        if (anchorChanged) tempo.ApplyTempoChange(newBeats[index].Bpm, index, newBeats);
        else if (signatureChanged) tempo.RecalculateBeatTimes(newBeats, index);

        return anchorChanged || signatureChanged;
    }
}

/// <summary>
///     The fields of the Beat dialog: tempo, time signature and whether the beat is an anchor, plus the tempo point's
///     transition (null keeps the one it has) and whether the beats after the next tempo point keep their times.
/// </summary>
public readonly record struct BeatProperties(double Bpm, int BeatsInMeasure, int NoteDenominator, bool IsAnchor,
    TempoTransition? Transition = null, bool KeepLaterBeats = false);
