using DotCharter.Services.Editing.ExternalPaste;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The <see cref="AttachTabStep" /> on the allow-list: an existing file with a Guitar Pro extension (the tab import's
///     own set, <see cref="GuitarProClipboardPaste.TabExtensions" />) becomes the project's recorded tab
///     (<see cref="AttachTabAction" />). The file is not read here; <c>get_tab</c> says when it cannot be read.
/// </summary>
internal sealed class AttachTabStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(AttachTabStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var path = ((AttachTabStep)step).FilePath;
        if (!GuitarProClipboardPaste.TabExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
        {
            return ChartOperationStepPlan.Refused(Codes.Malformed,
                $"{Path.GetFileName(path)} is not a Guitar Pro file ({string.Join(", ", GuitarProClipboardPaste.TabExtensions)})");
        }

        if (!File.Exists(path)) return ChartOperationStepPlan.Refused(Codes.Malformed, $"{Path.GetFileName(path)} does not exist");
        var action = new AttachTabAction(project, path);
        return action.HasEffect
            ? new ChartOperationStepPlan(action, 1, null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, $"the project already records {Path.GetFileName(path)}");
    }
}

/// <summary>Sets <see cref="ChartProject.GpSourceFile" /> and puts the old one back on undo; no chart data changes.</summary>
internal sealed class AttachTabAction(ChartProject project, string file) : IChartAction, ILinkPolicyAction
{
    private readonly string _before = project.GpSourceFile;

    public LinkPolicy LinkPolicy => LinkPolicy.Retain;

    public bool HasEffect => !string.Equals(_before, file, StringComparison.OrdinalIgnoreCase);

    public void Execute() => project.GpSourceFile = file;

    public void Undo() => project.GpSourceFile = _before;
}
