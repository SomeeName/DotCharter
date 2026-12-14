using DotCharter.Services.Editing.Events;
using DotCharter.Services.Editing.Phrases;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The <see cref="PropagatePhraseStep" /> on the allow-list: the Phrases panel's Propagate
///     (<see cref="PhrasePropagation.Plan" />, the same plan) from the iteration that starts at the step's position.
/// </summary>
internal sealed class PropagatePhraseStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(PropagatePhraseStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var propagate = (PropagatePhraseStep)step;
        if (ChordStepPlan.Resolve(project, propagate.Arrangement, propagate.Level, out var refusal) is not var (arrangement, level))
            return refusal!;
        var source = PhraseMarkers.Iterations(arrangement).Iterations.FirstOrDefault(pi => pi.Position == propagate.At);
        if (source is null)
            return ChartOperationStepPlan.Refused(Codes.UnknownMarker, $"no phrase iteration of \"{arrangement.Name}\" starts there");

        var plan = PhrasePropagation.Plan(arrangement, level, source);
        return plan.Action is { } action
            ? new ChartOperationStepPlan(action, plan.Targets, null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, "the phrase there has no other iteration");
    }
}

/// <summary>
///     The <see cref="StampSectionStep" /> on the allow-list: Stamp section (<see cref="SectionMarkerEdits.Stamp" />, the
///     same edit) with the section and phrase named, checked as a structure proposal checks names.
/// </summary>
internal sealed class StampSectionStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(StampSectionStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var stamp = (StampSectionStep)step;
        if (EventStepPlan.Resolve(project, stamp.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        if (EventStepPlan.CheckPosition(project, stamp.At) is { } offGrid) return offGrid;
        if (!ChartStructureProposalValidator.TryName(ChartStructureKind.Section, stamp.Section, out var section))
            return ChartOperationStepPlan.Refused(Codes.SectionName, $"\"{stamp.Section}\" is not a Rocksmith section name");
        var phrase = "";
        if (!string.IsNullOrEmpty(stamp.Phrase) && !ChartStructureProposalValidator.TryName(ChartStructureKind.Phrase, stamp.Phrase, out phrase))
        {
            return ChartOperationStepPlan.Refused(Codes.PhraseName,
                $"\"{stamp.Phrase}\" is not a phrase name Rocksmith keeps (letters A-Z, digits, spaces, _ and # only)");
        }

        return SectionMarkerEdits.Stamp(arrangement.EventPoints, stamp.At, section!, phrase ?? "") is { } action
            ? new ChartOperationStepPlan(action, 1, null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, $"the marker there is already {section}");
    }
}

/// <summary>
///     The <see cref="RenameSectionStep" /> on the allow-list: the Song tab's section rename
///     (<see cref="SectionMarkerEdits.Rename" />, the same edit).
/// </summary>
internal sealed class RenameSectionStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(RenameSectionStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var rename = (RenameSectionStep)step;
        if (SectionPlan.Count(project, rename.Section) == 0)
            return ChartOperationStepPlan.Refused(Codes.UnknownMarker, $"no marker is the section \"{rename.Section}\"");
        if (!ChartStructureProposalValidator.TryName(ChartStructureKind.Section, rename.NewName, out var name))
            return ChartOperationStepPlan.Refused(Codes.SectionName, $"\"{rename.NewName}\" is not a Rocksmith section name");
        return SectionMarkerEdits.Rename(project, rename.Section, name!) is { } action
            ? new ChartOperationStepPlan(action, SectionPlan.Count(project, rename.Section), null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, $"the section is already \"{name}\"");
    }
}

/// <summary>
///     The <see cref="DeleteSectionStep" /> on the allow-list: the Song tab's section delete
///     (<see cref="SectionMarkerEdits.Delete" />, the same edit).
/// </summary>
internal sealed class DeleteSectionStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(DeleteSectionStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var delete = (DeleteSectionStep)step;
        var count = SectionPlan.Count(project, delete.Section);
        return count > 0 && SectionMarkerEdits.Delete(project, delete.Section) is { } action
            ? new ChartOperationStepPlan(action, count, null)
            : ChartOperationStepPlan.Refused(Codes.UnknownMarker, $"no marker is the section \"{delete.Section}\"");
    }
}

/// <summary>What the section steps share.</summary>
internal static class SectionPlan
{
    /// <summary>How many markers, over every arrangement, are the section <paramref name="section" />.</summary>
    public static int Count(ChartProject project, string section) =>
        project.Arrangements.Sum(a => a.EventPoints.Count(e => e.Section == section));
}
