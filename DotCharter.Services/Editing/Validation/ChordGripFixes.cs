using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Core.Linking;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.HandShapes;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Validation;

/// <summary>
///     The Issues-tab fixes for a chord's notes, grip and hand shape, each one undo step on the live arrangement
///     (<see cref="MechanicalFixes" /> asks here):
///     <list type="bullet">
///         <item>I33, a chord that links into the next sound but is set to force no chord notes: that setting is turned off,
///         so the export writes the chord notes the link hangs on. The links themselves stay as they are.</item>
///         <item>L06, a template with a finger on an open string: that finger is taken off, the editor's own finger edit
///         (<see cref="SetTemplateFingersAction" />). The open string is part of the grip, so it is open for every chord
///         and hand shape on the template, and no repoint is needed.</item>
///         <item>D11, a chord no hand shape covers: the bar "Generate hand shapes" would add for it
///         (<see cref="ArrangementHandShapeGenerator" />, the same plan Fix chart runs), on every level that misses it, and
///         nothing else that plan would add. A hand shape that ran up to the chord is shortened to leave the minimum note
///         distance before it, as the spacing clean-up does, so the new bar does not start a D15.
///         A grip the bar has to mint is fingered in the song's style, from the project's other arrangements
///         (<see cref="ArrangementFingeringStyle.OfSong" />), as Fix chart's own auto-fix does.</item>
///     </list>
/// </summary>
public static class ChordGripFixes
{
    /// <summary>The fix of <paramref name="issue" /> when it is one of the findings above, or null.</summary>
    public static IChartAction? For(IChordNamingPolicy policy, Arrangement arrangement, ArrangementIssue issue, IList<BeatMarker>? beats,
        ChartProject? project = null)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(issue);
        return issue.Type switch
        {
            ArrangementIssueType.MissingLinkNextChordNotes => ShowChordNotes(arrangement, issue),
            ArrangementIssueType.FingerSetForOpenString => TakeFingerOffOpenString(arrangement, issue),
            ArrangementIssueType.ChordOutsideHandShape when beats != null => CoverChord(policy, arrangement, issue, beats, project),
            _ => null
        };
    }

    private static IChartAction? ShowChordNotes(Arrangement arrangement, ArrangementIssue issue)
    {
        if (issue.Chord is not { ForceNoNotes: true } chord) return null;
        if (arrangement.Levels.FirstOrDefault(l => l.Chords.Contains(chord)) is not { } level) return null;
        var shown = chord.Clone();
        shown.ForceNoNotes = false;
        return new MutateChordsAction(level.Chords, [chord], [chord.Clone()], [shown]);
    }

    private static IChartAction? TakeFingerOffOpenString(Arrangement arrangement, ArrangementIssue issue)
    {
        var id = issue.Chord?.TemplateId ?? issue.HandShape?.TemplateId;
        if (id is not { } templateId || issue.StringIndex is not { } stringIndex) return null;
        if (arrangement.FindChordTemplate(templateId) is not { } template) return null;
        if (!template.Frets.TryGetValue(stringIndex, out var fret) || fret > arrangement.Capo || template.GetFinger(stringIndex) <= 0)
            return null;
        var fingers = new Dictionary<int, int>(template.Fingers);
        fingers.Remove(stringIndex);
        return new SetTemplateFingersAction(template, new Dictionary<int, int>(template.Fingers), fingers, null);
    }

    private static IChartAction? CoverChord(IChordNamingPolicy policy, Arrangement arrangement, ArrangementIssue issue, IList<BeatMarker> beats,
        ChartProject? project)
    {
        if (issue.Chord is not { } chord) return null;
        var plan = ArrangementHandShapeGenerator.Plan(policy, arrangement, ArrangementFingeringStyle.OfSong(project, arrangement));
        var levels = plan.Levels
            .Select(l => new LevelHandShapePlan(l.Level, [.. l.HandShapes.Where(h => h.Chords.Any(c => c.Position == chord.Position))]))
            .Where(l => l.HandShapes.Count > 0)
            .ToList();
        if (levels.Count == 0) return null;
        var used = levels.SelectMany(l => l.HandShapes).SelectMany(h => h.Chords.Select(h.GripOf).Append(h.Template))
            .ToHashSet(ReferenceEqualityComparer.Instance);
        var minted = plan.MintedTemplates.Where(used.Contains).ToList();
        var actions = ArrangementHandShapeGenerator.BuildActions(policy, arrangement, new ArrangementHandShapePlan(minted, levels));
        foreach (var levelPlan in levels)
        {
            if (LeaveGapBefore(levelPlan.Level, chord.Position, beats, issue.Spacing ?? SpacingGap.AppDefault) is { } trim) actions.Add(trim);
        }

        return new CompositeAction(actions);
    }

    // The hand shapes on `level` that run up to the attack at `at`, ended the minimum note distance before it.
    private static IChartAction? LeaveGapBefore(ChartLevel level, FractionalPosition at, IList<BeatMarker> beats, SpacingGap spacing)
    {
        var gaps = HandShapeGap.For(level, beats, spacing);
        var targets = new List<HandShape>();
        var trimmed = new List<HandShape>();
        foreach (var shape in level.HandShapes)
        {
            if (shape.EndPosition > at || gaps.NextAttackFrom(shape.EndPosition) != at || !gaps.IsTooClose(shape)) continue;
            var next = shape.Clone();
            if (!gaps.TrimToGap(next)) continue;
            targets.Add(shape);
            trimmed.Add(next);
        }

        return targets.Count == 0 ? null : new MutateHandShapesAction(level.HandShapes, targets, targets.Select(h => h.Clone()).ToList(), trimmed);
    }
}
