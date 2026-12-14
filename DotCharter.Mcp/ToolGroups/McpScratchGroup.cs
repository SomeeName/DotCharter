using System.Text.Json;
using DotCharter.Mcp.Tools;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Mcp.McpToolEntry;

namespace DotCharter.Mcp.ToolGroups;

/// <summary>The scratch copies: open one, run steps on it, undo, restore points, turn it into a proposal, close it.</summary>
internal static class McpScratchGroup
{
    public static IEnumerable<McpToolEntry> Entries(McpToolContext c)
    {
        var scratch = c.Scratch;
        return
        [
            Write<NoArgs>("open_scratch", $"Copy the open project into a private scratch and get its id (at most {ChartScratchStore.MaxOpen}, dropped after {ChartScratchStore.IdleLimit.TotalMinutes:0} idle minutes). Chart reads take scratch: the id to read it.",
                (_, source) => scratch.OpenAsync(source)),
            Raw("apply_scratch_steps", "Run propose_steps steps (no revision) on a scratch, all or none; the live chart does not change.",
                McpJson.SchemaOf<ScratchStepsShape>(),
                (arguments, source) =>
                {
                    var id = McpScratchTools.SplitStepsArguments(arguments, out var steps);
                    return scratch.ApplyAsync(source, new ApplyScratchStepsArgs(id, McpProposalGroup.DecodeSteps(steps).Steps));
                }),
            Write<UndoScratchStepArgs>("undo_scratch_step", "Drop a scratch step (the last, or step: its id) and rerun the rest; steps that then fail come back in dropped.",
                (a, source) => scratch.UndoAsync(source, a)),
            Write<ScratchPointArgs>("snapshot_scratch", $"Name the scratch's state as a restore point (at most {ChartScratch.MaxSnapshots}).",
                (a, source) => scratch.SnapshotAsync(source, a)),
            Write<ScratchPointArgs>("restore_scratch", "Put a scratch back to a restore point.",
                (a, source) => scratch.RestoreAsync(source, a)),
            Write<ScratchToProposalArgs>("scratch_to_proposal", "Propose a scratch's net change (steps that cancel out are left out) as one propose_steps proposal, checked as usual.",
                (a, source) => scratch.ToProposalAsync(source, a)),
            Write<ScratchArgs>("close_scratch", "Drop a scratch.",
                (a, source) => Task.FromResult(scratch.Close(source, a)))
        ];
    }

    // The schema apply_scratch_steps shows: the steps are propose_steps' own, which that tool's schema spells out.
    private sealed record ScratchStepsShape(string Scratch, JsonElement[] Steps);
}
