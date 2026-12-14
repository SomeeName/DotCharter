using System.Text.RegularExpressions;
using DotCharter.Mcp.Tools;
using static DotCharter.Mcp.McpToolEntry;

namespace DotCharter.Mcp.ToolGroups;

/// <summary>The chart proposals: your proposals and the steps there are, the anchor, fingering, chord-name and structure proposals, propose_steps and describe_op.</summary>
internal static partial class McpProposalGroup
{
    public static IEnumerable<McpToolEntry> Entries(McpToolContext c)
    {
        var (proposals, propose) = (c.Proposals, c.Propose);
        var conflicts = new McpProposalConflictTools(c.Proposals, c.Ui, c.LiveChart, c.Propose);
        var pictures = new McpProposalPictureTool(c.Proposals, c.Ui, c.LiveChart, new ProposalPictures(c.Proposals, c.Deps.Images));
        return
        [
            Read<ListProposalsArgs>("list_proposals", "Your proposals: held, applied, rejected, stale or withdrawn (status filters). outOfDate on a held one: why it cannot apply now; an undo can fix it. history: also past runs' finished ones. partial: steps accepted in part (landed, dropped + notes).",
                (a, source) => propose.ListAsync(source, a)),
            Entry<WaitProposalArgs>("wait_proposal", "Wait until one of your proposals is applied, rejected or withdrawn, or timeoutSeconds (1-600, default 60) pass: state, appliedRevision, the charter's reason, partial (steps landed/dropped + notes).",
                true, (a, source) => new McpWaitProposalTool(c.Proposals).WaitAsync(source, a), timed: false),
            Read<WithdrawArgs>("get_proposal_conflicts", "For one of your held or stale propose_steps proposals: the steps that no longer fit the chart (step, op, reason, the parts that changed there and their measures) and the steps that still fit.",
                (a, source) => conflicts.ConflictsAsync(source, a)),
            Read<ProposalPicturesArgs>("get_proposal_pictures", "One of your held chart proposals' touched measures drawn as the 2D timeline shows them now and as they would look after it: a few stretches of a few measures, before then after, as PNG images (image: false sends sizes only). Nothing is drawn until you ask.",
                (a, source) => pictures.PicturesAsync(source, a)) with { Pages = false },
            Write<RecheckProposalArgs>("recheck_proposal", "Propose again the steps of one of your held or stale propose_steps proposals that still fit, skipping any that fail; once held, the old one is withdrawn.",
                (a, source) => conflicts.RecheckAsync(source, a)),
            Read<NoArgs>("list_operations", "Every chart step propose_steps takes, made from the app's own list: op, the fields it takes, what it does, the refusal codes it may give, and the refusals any step may meet; describe_op gives one step in full with an example. Needs no open chart.",
                (_, _) => Task.FromResult(McpStepCatalog.List(proposals.Operations))),
            Write<ProposeAnchorsArgs>("propose_anchors", "Propose FHP anchors for [start, end): they replace the anchors there, the first at start. Quote every note and chord in the span as read. base: a held proposal's id to check on top of (apply it first).",
                (a, source) => propose.AnchorsAsync(source, a)),
            Write<ProposeFingeringArgs>("propose_fingering", "Propose fingers (one per string, -1 for none) for listed chords, quoting each chord's position and frets. base: a held proposal's id to check on top of (apply it first).",
                (a, source) => propose.FingeringAsync(source, a)),
            Write<ProposeChordNamesArgs>("propose_chord_names", "Propose a name for each listed chord's shape, quoting its position and frets. base: a held proposal's id to check on top of (apply it first).",
                (a, source) => propose.ChordNamesAsync(source, a)),
            Write<ProposeStructureArgs>("propose_structure", "Propose sections and phrases to add, rename, move or remove on the beat grid, quoting each touched marker's position and name. splitHandShapesAtMarkers: true splits a hand shape held across a new phrase start there, on every level. base: a held proposal's id to check on top of (apply it first).",
                (a, source) => propose.StructureAsync(source, a)),
            // propose_steps names every step and leaves the detail to describe_op; a step the strict decode refuses gets its example.
            Raw("propose_steps",
                "Propose chart steps that run in order as one undo step, quoting the project revision from get_project; each step " +
                    "names its arrangements by index and name. The whole proposal is refused if a step cannot run or the result adds a chart finding; " +
                    "a malformed step comes back with its expected shape. Call describe_op with a step's name for its fields, refusals and an " +
                    "example before you send it. base: a held proposal's id to check on top of (apply it first). Steps: " + McpStepCatalog.Names() + ".",
                McpJson.SchemaOf<ProposeStepsShape>(),
                (arguments, source) => propose.StepsAsync(source, DecodeSteps(arguments))),
            Read<DescribeOpArgs>("describe_op",
                "One chart step of propose_steps by name (powerChord): what it does, its fields and what each means, its refusal codes and an " +
                "example payload. Needs no open chart.",
                (a, _) => Task.FromResult(McpStepCatalog.Describe(proposals.Operations, a.Name)))
        ];
    }

    /// <summary>
    ///     Decodes propose_steps' arguments, each step into its own contract; a step the strict decode refuses comes back with
    ///     its example. The ops are read first, so a bad op is refused as it always was; a fault inside a step names the
    ///     step as <see cref="OperationStepArg" />, as before the contracts.
    /// </summary>
    internal static ProposeStepsArgs DecodeSteps(string arguments)
    {
        try
        {
            try
            {
                _ = McpJson.Decode<StepOpProbe>(arguments);
            }
            catch (McpToolException e) when (!e.Message.Contains(OldStepName, StringComparison.Ordinal))
            {
                // Not an op fault: the full decode below names it.
            }

            return McpJson.Decode<ProposeStepsArgs>(arguments);
        }
        catch (McpToolException e)
        {
            throw new McpToolException(McpStepExamples.ExplainDecode(arguments, ContractName().Replace(e.Message, OldStepName)));
        }
    }

    private const string OldStepName = "DotCharter.Mcp.Tools.OperationStepArg";

    [GeneratedRegex(@"DotCharter\.Mcp\.Tools\.\w+StepArg\b")]
    private static partial Regex ContractName();
}
