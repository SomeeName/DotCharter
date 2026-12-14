using System.Globalization;
using DotCharter.Services.Editing.Quality;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     A finding named as <c>get_findings</c> lists it: its code, its time rounded to 0.1 ms (or, for a time an AI app
///     gave as measure.beat, the same 1/192 of a beat <c>get_findings</c> spelled it on) and, when given, its level.
/// </summary>
internal static class FindingLookup
{
    /// <summary>The rule findings of <paramref name="arrangement" /> the report lists under that name, built on <paramref name="project" />.</summary>
    public static List<QualityFinding> Find(ChartQualityReporter findings, ChartProject project, Arrangement arrangement, string code,
        double ms, int? level)
    {
        var rounded = Math.Round(ms, 1);
        return
        [
            .. findings.Build(project).Findings.Where(f => ReferenceEquals(f.Arrangement, arrangement) && f.Rule is not null
                && string.Equals(f.Code, code, StringComparison.OrdinalIgnoreCase)
                && f.TimeMs is { } at && (Math.Round(at, 1) == rounded || SameGridPoint(at, ms, project.Beats))
                && (level is not { } wanted || (f.Level is { } owner && arrangement.Levels.IndexOf(owner) == wanted)))
        ];
    }

    private static bool SameGridPoint(double a, double b, IList<BeatMarker> beats) =>
        beats.Count >= 2 && TimelineMath.PositionFromMs(a, beats) == TimelineMath.PositionFromMs(b, beats);

    /// <summary>"E04 at 1234.5 ms in "Lead"", for a refusal's reason.</summary>
    public static string Where(Arrangement arrangement, string code, double ms) =>
        $"{code} at {Math.Round(ms, 1).ToString(CultureInfo.InvariantCulture)} ms in \"{arrangement.Name}\"";
}

/// <summary>
///     The <see cref="AddAnnotationStep" /> on the allow-list: the Annotations panel's Add (<see cref="AddAnnotationAction" />,
///     the same action), at the step's time instead of the playhead.
/// </summary>
internal sealed class AddAnnotationStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(AddAnnotationStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var add = (AddAnnotationStep)step;
        if (!double.IsFinite(add.Ms) || add.Ms < 0 || !Enum.IsDefined(add.Kind))
            return ChartOperationStepPlan.Refused(Codes.Malformed, "the annotation needs a time at or after 0:00 and a known kind");
        if (string.IsNullOrWhiteSpace(add.Text)) return ChartOperationStepPlan.Refused(Codes.NameInvalid, "an annotation needs a text");
        var annotation = new ChartAnnotation { TimeMs = add.Ms, Text = add.Text.Trim(), Kind = add.Kind };
        return new ChartOperationStepPlan(new AddAnnotationAction(project.Annotations, annotation), 1, null);
    }
}

/// <summary>
///     The <see cref="EditAnnotationStep" /> on the allow-list: the Annotations panel's text and kind edits
///     (<see cref="SetAnnotationTextAction" />, <see cref="SetAnnotationKindAction" />), together in one step.
/// </summary>
internal sealed class EditAnnotationStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(EditAnnotationStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var edit = (EditAnnotationStep)step;
        if (edit.Text is null && edit.Kind is null) return ChartOperationStepPlan.Refused(Codes.Malformed, "the step changes neither text nor kind");
        if (edit.Kind is { } wanted && !Enum.IsDefined(wanted)) return ChartOperationStepPlan.Refused(Codes.Malformed, "unknown annotation kind");
        if (AnnotationPlan.Find(project, edit.Annotation, out var refusal) is not { } annotation) return refusal!;
        if (edit.Text is { } raw && string.IsNullOrWhiteSpace(raw)) return ChartOperationStepPlan.Refused(Codes.NameInvalid, "an annotation needs a text");

        List<IChartAction> actions = [];
        if (edit.Text?.Trim() is { } text && !string.Equals(text, annotation.Text, StringComparison.Ordinal))
            actions.Add(new SetAnnotationTextAction(annotation, text));
        if (edit.Kind is { } kind && kind != annotation.Kind) actions.Add(new SetAnnotationKindAction(annotation, kind));
        return actions.Count == 0
            ? ChartOperationStepPlan.Refused(Codes.NoChange, $"annotation {edit.Annotation} already reads so")
            : new ChartOperationStepPlan(new CompositeAction(actions), actions.Count, null);
    }
}

/// <summary>The <see cref="ResolveAnnotationStep" /> on the allow-list: the Annotations panel's Resolve (<see cref="SetAnnotationResolvedAction" />).</summary>
internal sealed class ResolveAnnotationStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(ResolveAnnotationStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var resolve = (ResolveAnnotationStep)step;
        if (AnnotationPlan.Find(project, resolve.Annotation, out var refusal) is not { } annotation) return refusal!;
        return annotation.Resolved == resolve.Resolved
            ? ChartOperationStepPlan.Refused(Codes.NoChange, $"annotation {resolve.Annotation} is already {(resolve.Resolved ? "resolved" : "open")}")
            : new ChartOperationStepPlan(new SetAnnotationResolvedAction(annotation, resolve.Resolved), 1, null);
    }
}

/// <summary>The <see cref="DeleteAnnotationStep" /> on the allow-list: the Annotations panel's Delete (<see cref="RemoveAnnotationAction" />).</summary>
internal sealed class DeleteAnnotationStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(DeleteAnnotationStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var delete = (DeleteAnnotationStep)step;
        return AnnotationPlan.Find(project, delete.Annotation, out var refusal) is { } annotation
            ? new ChartOperationStepPlan(new RemoveAnnotationAction(project.Annotations, annotation), 1, null)
            : refusal!;
    }
}

internal static class AnnotationPlan
{
    /// <summary>Annotation <paramref name="index" /> of the project's list, as <c>get_annotations</c> lists it.</summary>
    public static ChartAnnotation? Find(ChartProject project, int index, out ChartOperationStepPlan? refusal)
    {
        refusal = index >= 0 && index < project.Annotations.Count
            ? null
            : ChartOperationStepPlan.Refused(Codes.UnknownAnnotation, $"there is no annotation {index} (the project has {project.Annotations.Count})");
        return refusal is null ? project.Annotations[index] : null;
    }
}

/// <summary>The <see cref="SetBookmarkStep" /> on the allow-list: Edit > Bookmarks' Set here (<see cref="SetBookmarkAction" />), at the step's time.</summary>
internal sealed class SetBookmarkStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetBookmarkStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var set = (SetBookmarkStep)step;
        if (BookmarkPlan.SlotRefusal(set.Slot) is { } refusal) return refusal;
        if (!double.IsFinite(set.Ms) || set.Ms < 0) return ChartOperationStepPlan.Refused(Codes.Malformed, "a bookmark needs a time at or after 0:00");
        var action = new SetBookmarkAction(project.Bookmarks, set.Slot, set.Ms, static () => { });
        return action.HasEffect
            ? new ChartOperationStepPlan(action, 1, null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, $"bookmark {set.Slot} is already there");
    }
}

/// <summary>The <see cref="ClearBookmarkStep" /> on the allow-list: Edit > Bookmarks' Clear (<see cref="SetBookmarkAction" /> to none).</summary>
internal sealed class ClearBookmarkStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(ClearBookmarkStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var clear = (ClearBookmarkStep)step;
        if (BookmarkPlan.SlotRefusal(clear.Slot) is { } refusal) return refusal;
        var action = new SetBookmarkAction(project.Bookmarks, clear.Slot, null, static () => { });
        return action.HasEffect
            ? new ChartOperationStepPlan(action, 1, null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, $"bookmark {clear.Slot} is empty");
    }
}

internal static class BookmarkPlan
{
    public static ChartOperationStepPlan? SlotRefusal(int slot) => slot is >= 0 and < SetBookmarkAction.SlotCount
        ? null
        : ChartOperationStepPlan.Refused(Codes.BookmarkSlot, $"bookmark slots are 0 to {SetBookmarkAction.SlotCount - 1}");
}

/// <summary>
///     The <see cref="IgnoreFindingStep" /> on the allow-list: the Issues tab's Ignore (<see cref="SetIgnoredFindingsAction" />
///     over <see cref="FindingIgnores.EntryFor(ArrangementIssue, ChartProject)" />, the same entry), for the finding <c>get_findings</c> listed. The entry
///     says an AI app ignored it, and when (<paramref name="clock" />), so the Issues tab can show it.
/// </summary>
internal sealed class IgnoreFindingStepPlanner(TimeProvider? clock = null) : IChartOperationStepPlanner
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public Type StepType => typeof(IgnoreFindingStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var ignore = (IgnoreFindingStep)step;
        if (IgnorePlan.Found(project, ignore.Arrangement, ignore.Code, ignore.Ms, ignore.Level, ignore.Findings, out var refusal) is not { } found)
            return refusal!;
        var issues = found.Select(f => f.Rule!).ToList();
        if (!issues.Any(FindingIgnores.IsIgnorable))
            return ChartOperationStepPlan.Refused(Codes.NotIgnorable, "that finding is an error, and an error is never ignored");
        var now = _clock.GetUtcNow();
        var action = new SetIgnoredFindingsAction(project.IgnoredFindings,
            issues.Where(FindingIgnores.IsIgnorable).Select(i => FindingIgnores.EntryFor(i, project, IgnoredFindingSource.Mcp, now, ignore.Reason)), []);
        return action.HasEffect
            ? new ChartOperationStepPlan(action, 1, null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, "that finding is already ignored");
    }
}

/// <summary>The <see cref="UnignoreFindingStep" /> on the allow-list: the Issues tab's Stop ignoring (<see cref="SetIgnoredFindingsAction" />).</summary>
internal sealed class UnignoreFindingStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(UnignoreFindingStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var restore = (UnignoreFindingStep)step;
        if (IgnorePlan.Found(project, restore.Arrangement, restore.Code, restore.Ms, restore.Level, restore.Findings, out var refusal) is not { } found)
            return refusal!;
        var action = new SetIgnoredFindingsAction(project.IgnoredFindings, [], found.Select(f => FindingIgnores.EntryFor(f.Rule!, project)));
        return action.HasEffect
            ? new ChartOperationStepPlan(action, 1, null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, "that finding is not ignored");
    }
}

internal static class IgnorePlan
{
    public static List<QualityFinding>? Found(ChartProject project, ChartArrangementTarget target, string code, double ms, int? level,
        ChartQualityReporter? findings, out ChartOperationStepPlan? refusal)
    {
        refusal = string.IsNullOrWhiteSpace(code) || !double.IsFinite(ms) || findings is null
            ? ChartOperationStepPlan.Refused(Codes.Malformed, "the step names no finding code or no time")
            : null;
        if (refusal is not null) return null;
        if (target.Resolve(project) is not { } arrangement)
        {
            refusal = ChartOperationStepPlan.Refused(Codes.UnknownArrangement, $"there is no arrangement {target.Index} named \"{target.Name}\"");
            return null;
        }

        var found = FindingLookup.Find(findings!, project, arrangement, code, ms, level);
        if (found.Count > 0) return found;
        refusal = ChartOperationStepPlan.Refused(Codes.UnknownFinding, $"there is no finding {FindingLookup.Where(arrangement, code, ms)}");
        return null;
    }
}
