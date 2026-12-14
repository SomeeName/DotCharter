using System.Text.Json.Nodes;
using DotCharter.Core.Linking;
using DotCharter.Services.Editing.Catalog;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Tone.Diagnostics;
using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Logging;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The proposal tools. A proposal is read off the live chart on the UI thread (the arrangement,
///     its revision, a scratch copy), then checked off the UI thread by <see cref="ChartProposalHost" />,
///     one at a time. The answer is at once: <c>held</c> with an id, or <c>rejected</c> with one
///     <c>{code, reason, at}</c> row per problem found (all of them, each at its own spot). With
///     <c>dryRun: true</c> the same checks run and nothing is held: <c>checked</c> or <c>rejected</c>.
///     Nothing here writes the chart; only the charter applies.
/// </summary>
internal sealed partial class McpProposalTools(ChartProposalHost host, IUiDispatcher ui, IMcpOpenChart chart, ChartQualityReporter findings,
    IAppLogger? logger = null, Func<MeasureContentOptions>? linkRule = null, Func<AppConfig>? config = null, McpTempoTools? tempo = null,
    IPhraseCatalogService? riffs = null,
    IProjectMediaCommands? media = null)
{
    // The per-user riff library the Riff library panel edits; the riff steps read and change it.
    private readonly IPhraseCatalogService? _riffs = riffs;

    // The recording alignments get_recording_alignment holds and the settings the default start silence is kept in.
    private readonly McpTempoTools _tempo = tempo ?? new McpTempoTools(ui, chart, null);

    // The quality report get_findings reads, with the song audio's length as it does, so a finding step finds the
    // finding the client was shown (an after-song-end I29 included).
    private ChartQualityReporter Findings => findings.WithAudioLength(chart.AudioLengthMs);

    // The song audio's length for the host's chart checks; null when no audio is loaded.
    private double? AudioLength => chart.AudioLengthMs > 0 ? chart.AudioLengthMs : null;

    // The settings Fix chart reads in the editor (the improvement switches), so a fixChart step plans as the menu would.
    private readonly Func<AppConfig> _config = config ?? (() => new AppConfig());

    // The comparison rule a new link group is held equal under: the editor's, from the app's settings (spacing gap).
    private readonly Func<MeasureContentOptions> _linkRule = linkRule ?? (() => MeasureContentOptions.Detection);
    private readonly SemaphoreSlim _queue = new(1, 1);

    public Task<object> AnchorsAsync(string source, ProposeAnchorsArgs a) =>
        ProposeAsync(source, ChartProposalKind.Anchors, a.DryRun == true, a.Arrangement, a.ArrangementName, a.Revision, a.Level, a.Base, (scope, request) => request with
        {
            Start = At(scope, a.Start),
            End = a.End is null ? null : At(scope, a.End),
            Anchors = [.. a.Anchors.Select(x => new ProposalAnchor(At(scope, x.At), x.Fret, x.Width))],
            Notes = [.. a.Notes.Select(x => new ProposalNote(At(scope, x.At), x.String, x.Fret))],
            Chords = [.. a.Chords.Select(x => new ProposalChord(At(scope, x.At), x.Frets))]
        });

    public Task<object> FingeringAsync(string source, ProposeFingeringArgs a) =>
        ProposeAsync(source, ChartProposalKind.Fingering, a.DryRun == true, a.Arrangement, a.ArrangementName, a.Revision, a.Level, a.Base, (scope, request) => request with
        {
            Chords = [.. a.Chords.Select(x => new ProposalChord(At(scope, x.At), x.Frets, x.Fingers))]
        });

    public Task<object> ChordNamesAsync(string source, ProposeChordNamesArgs a) =>
        ProposeAsync(source, ChartProposalKind.ChordNames, a.DryRun == true, a.Arrangement, a.ArrangementName, a.Revision, a.Level, a.Base, (scope, request) => request with
        {
            Chords = [.. a.Chords.Select(x => new ProposalChord(At(scope, x.At), x.Frets, Name: x.Name))]
        });

    public Task<object> StructureAsync(string source, ProposeStructureArgs a) =>
        ProposeAsync(source, ChartProposalKind.Structure, a.DryRun == true, a.Arrangement, a.ArrangementName, a.Revision, null, a.Base, (scope, request) => request with
        {
            Structure = [.. a.Changes.Select(x => new ChartStructureChange(x.Op, x.Kind,
                x.From is null ? null : At(scope, x.From), x.OldName, x.To is null ? null : At(scope, x.To), x.Name)
            {
                SplitHandShapes = a.SplitHandShapesAtMarkers == true ? _config() : null
            })]
        });

    public Task<object> ToneAsync(string source, ProposeToneArgs a) => ProposeToneAsync(source, ChartProposalKind.ToneCreate, a.DryRun == true,
        new ToneProposalRequest(a.Key) { Name = a.Name, VolumeDb = a.VolumeDb, Descriptors = a.Descriptors, Gear = Gear(a.Gear) });

    /// <summary>A tone of another project copied as it is: read here, off the UI thread, then checked like a new tone.</summary>
    public async Task<object> ToneImportAsync(string source, ProposeToneImportArgs a)
    {
        await ui.InvokeAsync(() => McpChartScope.RequireProject(chart));
        var tone = await McpToneReader.ImportableAsync(chart, ui, a.Project, a.Key);
        return await ProposeToneAsync(source, ChartProposalKind.ToneCreate, a.DryRun == true, new ToneProposalRequest(tone.Key) { Import = tone });
    }

    public Task<object> ToneEditAsync(string source, ProposeToneEditArgs a) => ProposeToneAsync(source, ChartProposalKind.ToneEdit, a.DryRun == true,
        new ToneProposalRequest(a.Key)
        {
            Revision = a.Revision, Name = a.Name, VolumeDb = a.VolumeDb, Descriptors = a.Descriptors, Gear = Gear(a.Gear)
        });

    public Task<object> ToneRenameAsync(string source, ProposeToneRenameArgs a) => ProposeToneAsync(source, ChartProposalKind.ToneRename, a.DryRun == true,
        new ToneProposalRequest(a.Key) { Revision = a.Revision, NewKey = a.NewKey });

    public Task<object> ToneDeleteAsync(string source, ProposeToneDeleteArgs a) => ProposeToneAsync(source, ChartProposalKind.ToneDelete, a.DryRun == true,
        a.RemoveUnused == true
            ? new ToneProposalRequest("") { RemoveUnused = true, Revision = 0 }
            : new ToneProposalRequest(a.Key ?? "") { Revision = a.Revision ?? 0 });

    public Task<object> ArrangementTonesAsync(string source, ProposeArrangementTonesArgs a) =>
        ProposeAsync(source, ChartProposalKind.ToneSlots, a.DryRun == true, a.Arrangement, a.ArrangementName, a.Revision, null, a.Base, (_, request) => request with
        {
            Tone = new ToneProposalRequest("") { Assignment = new ArrangementTonesProposal(a.Default, a.Tones) }
        });

    // The steps name their own arrangements, so the proposal has none; it quotes the project's revision.
    public async Task<object> StepsAsync(string source, ProposeStepsArgs a)
    {
        var prepared = await ui.InvokeAsync(() =>
        {
            var project = McpChartScope.RequireProject(chart);
            var grid = new McpGrid(project.Beats);
            if (project.GetRevision() != a.ProjectRevision)
            {
                return new Prepared(grid, null, null, new ChartProposalRejection(ChartProposalRejectionCodes.StaleRevision, McpChartScope.EarlierRunReason(a.ProjectRevision) ??
                    $"the project changed since you read it (revision {project.GetRevision()} now, {a.ProjectRevision} quoted); read it again"));
            }

            // The copy carries the project's revision, so the host's check and the held proposal quote the live one.
            var copy = ProjectCopy(project);
            var built = BuildSteps(grid, a.Steps, project.Bpm, out var spelled);
            return new Prepared(spelled, copy, new ChartProposalRequest(source, ChartProposalKind.Operations, -1, "", copy.GetRevision())
            {
                Operations = built,
                SkipFailingSteps = a.SkipFailingSteps == true,
                AudioLengthMs = AudioLength,
                BaseId = string.IsNullOrWhiteSpace(a.Base) ? null : a.Base
            }, null);
        });
        return await SubmitAsync(source, ChartProposalKind.Operations, prepared, a.DryRun == true, a.Steps);
    }

    // A step the server cannot read is refused with its number and the example describe_op gives for it.
    private ChartOperationStep Read(McpGrid grid, ChartStepArg step, int number)
    {
        try
        {
            step.Check();
            return McpTemplateRefs.WithFrets(step.Plan(new McpStepContext(grid, chart, _config, _linkRule, Findings, _riffs, _tempo, media)), step);
        }
        catch (McpToolException e)
        {
            throw new McpToolException(McpStepExamples.Refusal(number, step.Op, e.Message));
        }
    }

    /// <summary>The chart steps the arguments name, positions spelled on <paramref name="grid" />.</summary>
    internal IReadOnlyList<ChartOperationStep> BuildSteps(McpGrid grid, IEnumerable<ChartStepArg> steps, double projectBpm = 0) =>
        BuildSteps(grid, steps, projectBpm, out _);

    /// <summary>
    ///     The chart steps the arguments name. Each step's positions are spelled on the grid as the steps before it leave it:
    ///     after an addMeasures at the end, a later step may name the new bars. <paramref name="after" /> is that grid after
    ///     the last step, to spell the answer on.
    /// </summary>
    internal IReadOnlyList<ChartOperationStep> BuildSteps(McpGrid grid, IEnumerable<ChartStepArg> steps, double projectBpm, out McpGrid after)
    {
        var built = new List<ChartOperationStep>();
        foreach (var step in steps)
        {
            var read = Read(grid, step, built.Count + 1);
            built.Add(read);
            if (read is AddMeasuresStep { AtStart: false } add) grid = grid.WithMeasuresAppended(add.Count, projectBpm);
        }

        after = grid;
        return built;
    }

    /// <summary>
    ///     Proposes steps already built (a scratch's) against the live project, as propose_steps would at its
    ///     current revision. <paramref name="steps" /> reads them on the UI thread, or gives the refusal.
    /// </summary>
    internal async Task<object> ProposeBuiltStepsAsync(string source, Func<ChartProject, (IReadOnlyList<ChartOperationStep>? Steps, ChartProposalRejection? Refusal)> steps,
        bool dryRun, bool skipFailingSteps = false)
    {
        var (grid, verdict) = await ProposeBuiltAsync(source, steps, dryRun, skipFailingSteps);
        return Answer(grid, verdict, null);
    }

    // ProposeBuiltStepsAsync's verdict, before it is put into words.
    internal async Task<(McpGrid Grid, ChartProposalVerdict Verdict)> ProposeBuiltAsync(string source,
        Func<ChartProject, (IReadOnlyList<ChartOperationStep>? Steps, ChartProposalRejection? Refusal)> steps, bool dryRun, bool skipFailingSteps)
    {
        var prepared = await ui.InvokeAsync(() =>
        {
            var project = McpChartScope.RequireProject(chart);
            var grid = new McpGrid(project.Beats);
            var (built, refusal) = steps(project);
            if (built is null) return new Prepared(grid, null, null, refusal);
            var copy = ProjectCopy(project);
            return new Prepared(grid, copy, new ChartProposalRequest(source, ChartProposalKind.Operations, -1, "", copy.GetRevision())
            {
                Operations = built,
                SkipFailingSteps = skipFailingSteps,
                AudioLengthMs = AudioLength
            }, null);
        });
        return (prepared.Grid, await VerdictAsync(source, ChartProposalKind.Operations, prepared, dryRun));
    }

    /// <summary>
    ///     separate_stems: one <see cref="SeparateStemsStep" /> held for the charter to apply in the app; refused when the song
    ///     has any stem archive (stems are never made again, replaced or deleted over MCP) or anything else
    ///     <see cref="IProjectMediaCommands.StemsRefusal" /> names.
    /// </summary>
    public Task<object> SeparateStemsAsync(string source, SeparateStemsArgs a) =>
        StepsAsync(source, new ProposeStepsArgs(a.ProjectRevision, [new SeparateStemsStepArg()], a.DryRun));

    /// <summary>
    ///     revert_proposal: holds a revert of one of the caller's applied proposals for the charter to apply; it
    ///     is never applied here. Refused when that proposal cannot be reverted or its places were edited since.
    /// </summary>
    public Task<object> RevertAsync(string source, RevertArgs a) => ui.InvokeAsync<object>(() =>
    {
        var project = McpChartScope.RequireProject(chart);
        var verdict = host.List(source).Any(p => p.Id == a.Id)
            ? host.ProposeRevert(project, source, a.Id)
            : ChartProposalVerdict.Refused(ChartProposalRejectionCodes.NotRevertable, $"none of your proposals has the id \"{a.Id}\"; call list_proposals");
        return Answer(new McpGrid(project.Beats), Logged(source, ChartProposalKind.Operations, verdict), null);
    });

    public Task<object> ListAsync(string source, ListProposalsArgs a) => ui.InvokeAsync<object>(() =>
    {
        var project = McpChartScope.RequireProject(chart);
        var grid = new McpGrid(project.Beats);
        var wanted = StatusFilter(a.Status);
        var rows = host.List(source).Where(p => wanted is null || p.Status == wanted).Select(p => new
        {
            id = p.Id,
            kind = Kind(p.Kind),
            status = p.Status.ToString().ToLowerInvariant(),
            arrangement = p.Kind.IsProjectWide() ? (int?)null : p.ArrangementIndex,
            arrangementName = p.Kind.IsProjectWide() ? null : p.ArrangementName,
            level = p.Kind.IsTone() || p.Kind.IsProjectWide() ? (int?)null : p.LevelIndex,
            tone = p.Kind.IsProjectTone() ? p.Tone?.Subject : null,
            from = p.Kind == ChartProposalKind.Anchors ? grid.Spell(p.Start) : null,
            to = p.End is { } end ? grid.Spell(end) : null,
            changes = p.ChangeCount,
            staleReason = p.StaleReason,
            @base = p.BaseId,
            reverts = p.Revert?.Of,
            revertedBy = p.RevertedBy,
            reason = p.Reason,
            appliedRevision = p.AppliedRevision,
            partial = McpWaitProposalTool.Partial(p),
            clearedFindings = p.Status == ChartProposalStatus.Held ? McpClearedFindings.Cleared(grid, p) : null,
            clearedMore = p.Status == ChartProposalStatus.Held ? McpClearedFindings.More(p) : null,
            outOfDate = host.OutOfDateReason(p.Id, project)
        }).ToList();
        if (a.History != true) return new { projectId = project.ProjectId, proposals = rows };
        var history = project.ProposalHistory.Select(e => new
        {
            id = e.Id,
            title = e.Title,
            created = e.Created,
            status = e.Status.ToString().ToLowerInvariant(),
            at = e.At,
            by = e.By == ProposalActor.Mcp ? "mcp" : "charter"
        }).ToList();
        return new { projectId = project.ProjectId, proposals = rows, history };
    });

    public async Task<object> WithdrawAsync(string source, WithdrawArgs a)
    {
        if (await ui.InvokeAsync(() => host.Withdraw(source, a.Id, chart.Project))) return new { id = a.Id, withdrawn = true };
        var reason = a.Id.EndsWith("-" + host.RunTag, StringComparison.Ordinal)
            ? "none of your held or stale proposals has that id; call list_proposals"
            : $"that id is not from this run of DotCharter (ids now end with -{host.RunTag}); proposals from before a restart are gone, call list_proposals";
        return new { id = a.Id, withdrawn = false, reason };
    }

    private static ChartProposalStatus? StatusFilter(string? status)
    {
        if (status is null) return null;
        foreach (var value in Enum.GetValues<ChartProposalStatus>())
        {
            if (string.Equals(value.ToString(), status, StringComparison.OrdinalIgnoreCase)) return value;
        }

        throw new McpToolException($"there is no proposal status \"{status}\"; use one of " +
            string.Join(", ", Enum.GetValues<ChartProposalStatus>().Select(v => v.ToString().ToLowerInvariant())));
    }

    private async Task<object> ProposeAsync(string source, ChartProposalKind kind, bool dryRun, int index, string name, long revision,
        int? level, string? baseId, Func<McpChartScope, ChartProposalRequest, ChartProposalRequest> build)
    {
        var prepared = await ui.InvokeAsync(() => Prepare(source, kind, index, name, revision, level, baseId, build));
        return await SubmitAsync(source, kind, prepared, dryRun);
    }

    // A tone belongs to the project, so there is no arrangement or grid position; the planner compares the tone's own revision.
    private async Task<object> ProposeToneAsync(string source, ChartProposalKind kind, bool dryRun, ToneProposalRequest tone)
    {
        var prepared = await ui.InvokeAsync(() =>
        {
            var project = McpChartScope.RequireProject(chart);
            return new Prepared(new McpGrid(project.Beats), ProjectCopy(project),
                new ChartProposalRequest(source, kind, -1, "", 0) { Tone = tone }, null);
        });
        return await SubmitAsync(source, kind, prepared, dryRun);
    }

    // A dry run (dryRun: true) runs the same checks and answers "checked" or "rejected" with every problem, holding nothing.
    private async Task<object> SubmitAsync(string source, ChartProposalKind kind, Prepared prepared, bool dryRun, ChartStepArg[]? steps = null) =>
        Answer(prepared.Grid, await VerdictAsync(source, kind, prepared, dryRun), steps);

    private async Task<ChartProposalVerdict> VerdictAsync(string source, ChartProposalKind kind, Prepared prepared, bool dryRun)
    {
        if (prepared.Refusal is { } refusal) return Logged(source, kind, ChartProposalVerdict.Refused(refusal) with { IsDryRun = dryRun });

        await _queue.WaitAsync();
        try
        {
            return Logged(source, kind, host.Propose(prepared.Copy!, prepared.Request! with { DryRun = dryRun }));
        }
        finally
        {
            _queue.Release();
        }
    }

    private Prepared Prepare(string source, ChartProposalKind kind, int index, string name, long revision, int? level, string? baseId,
        Func<McpChartScope, ChartProposalRequest, ChartProposalRequest> build)
    {
        var scope = McpChartScope.Open(chart, index, name, level);
        if (scope.Revision != revision)
        {
            return new Prepared(scope.Grid, null, null, new ChartProposalRejection(ChartProposalRejectionCodes.StaleRevision, McpChartScope.EarlierRunReason(revision) ??
                $"the arrangement changed since you read it (revision {scope.Revision} now, {revision} quoted); read it again"));
        }

        ChartProposalRequest request;
        try
        {
            request = build(scope, new ChartProposalRequest(source, kind, index, name, revision) { LevelIndex = scope.LevelIndex });
        }
        catch (GridPositionException e)
        {
            return new Prepared(scope.Grid, null, null, new ChartProposalRejection(ChartProposalRejectionCodes.Malformed, e.Message));
        }

        // The host checks on a scratch copy off the UI thread; the copy's arrangement has its own revision counter.
        var copy = ChartProjectCloner.Clone(scope.Project);
        return new Prepared(scope.Grid, copy, request with
        {
            Revision = copy.Arrangements[index].GetRevision(),
            BaseId = string.IsNullOrWhiteSpace(baseId) ? null : baseId
        }, null);
    }

    /// <summary>Logs a proposal's verdict: id, kind and the rejection codes, never the chart's contents.</summary>
    private ChartProposalVerdict Logged(string source, ChartProposalKind kind, ChartProposalVerdict verdict)
    {
        if (logger is null) return verdict;
        var dry = verdict.IsDryRun ? "dry run, " : "";
        logger.Info(AppLogCategory.Mcp, verdict.Proposal is { } held
            ? verdict.IsDryRun
                ? $"Proposal from '{source}': {Kind(kind)}, {dry}checked, {held.ChangeCount} change(s)."
                : $"Proposal {held.Id} from '{source}': {Kind(kind)}, held, {held.ChangeCount} change(s)."
            : $"Proposal from '{source}': {Kind(kind)}, {dry}rejected ({string.Join(", ", verdict.Rejections.Select(r => r.Code).Distinct())}).");
        return verdict;
    }

    // Null (left out of the answer) when no step has anything to add.
    private static string[]? Notes(ChartProposalVerdict verdict) => verdict.Notes.Count == 0 ? null : [.. verdict.Notes];

    internal static object Answer(McpGrid grid, ChartProposalVerdict verdict, ChartStepArg[]? steps)
    {
        // A planner that failed is an error, never an empty "would change nothing".
        if (verdict.PreviewError is { } fault) throw new McpToolException(fault);
        if (verdict.Proposal is { } held)
        {
            return verdict.IsDryRun
                ? new { status = "checked", dryRun = true, kind = Kind(held.Kind), changes = held.ChangeCount, wouldChange = Preview(grid, verdict.Preview), clearedFindings = McpClearedFindings.Cleared(grid, held), clearedMore = McpClearedFindings.More(held), skipped = Rows(grid, verdict.Skipped, steps), notes = Notes(verdict) }
                : new { status = "held", id = held.Id, kind = Kind(held.Kind), changes = held.ChangeCount, clearedFindings = McpClearedFindings.Cleared(grid, held), clearedMore = McpClearedFindings.More(held), skipped = Rows(grid, verdict.Skipped, steps), notes = Notes(verdict) };
        }

        // A row about a chart finding names the finding and what its code means (get_finding_codes lists them all).
        var rejections = Rows(grid, verdict.Rejections, steps);
        return verdict.IsDryRun
            ? new { status = "rejected", dryRun = true, rejections, wouldChange = Preview(grid, verdict.Preview) }
            : new { status = "rejected", rejections };
    }

    // One {code, reason, at, finding, meaning, example} row per rejection (or left-out step); null for none, so the answer leaves it out.
    private static List<object>? Rows(McpGrid grid, IReadOnlyList<ChartProposalRejection> rejections, ChartStepArg[]? steps) =>
        rejections.Count == 0 ? null :
        [
            .. rejections.Select(r => (object)new
            {
                code = r.Code,
                reason = r.Reason,
                at = r.At is { } at ? grid.Spell(at) : null,
                finding = r.Finding,
                meaning = McpFindingCodes.Meaning(r.Finding),
                example = Example(r, steps)
            })
        ];

    // A malformed step's row carries the example describe_op gives for that step, so the client sees the shape it expected.
    private static JsonObject? Example(ChartProposalRejection row, ChartStepArg[]? steps) =>
        row.Code == ChartProposalRejectionCodes.Malformed && row.Step is { } number && steps is not null && number >= 1 && number <= steps.Length
            ? McpStepExamples.Example(steps[number - 1].Op)
            : null;

    // What a dry run would change, per arrangement: hand shapes with their template, anchors and templates.
    private static object? Preview(McpGrid grid, ChartChangePreview? preview) => preview is null ? null : new
    {
        truncated = preview.Truncated,
        arrangements = preview.Arrangements.Select(a => new
        {
            arrangement = a.Index,
            arrangementName = a.Name,
            addedHandShapes = a.AddedHandShapes.Select(h => Shape(grid, h)),
            removedHandShapes = a.RemovedHandShapes.Select(h => Shape(grid, h)),
            addedAnchors = a.AddedAnchors.Select(x => new { level = x.Level, at = grid.Spell(x.At), fret = x.Fret, width = x.Width }),
            removedAnchors = a.RemovedAnchors.Select(x => new { level = x.Level, at = grid.Spell(x.At), fret = x.Fret, width = x.Width }),
            addedTemplates = a.AddedTemplates.Select(Template),
            removedTemplates = a.RemovedTemplates.Select(Template)
        })
    };

    private static object Shape(McpGrid grid, PreviewHandShape h) => new
    {
        level = h.Level,
        start = grid.Spell(h.Start),
        end = grid.Spell(h.End),
        templateId = h.TemplateId,
        templateName = h.TemplateName,
        frets = h.Frets,
        fingers = h.Fingers
    };

    private static object Template(PreviewTemplate t) => new { id = t.Id, name = t.Name, frets = t.Frets, fingers = t.Fingers, arpeggio = t.Arpeggio };

    internal static string Kind(ChartProposalKind kind) => kind switch
    {
        ChartProposalKind.Anchors => "anchors",
        ChartProposalKind.Fingering => "fingering",
        ChartProposalKind.ChordNames => "chordNames",
        ChartProposalKind.Structure => "structure",
        ChartProposalKind.ToneCreate => "tone",
        ChartProposalKind.ToneEdit => "toneEdit",
        ChartProposalKind.ToneRename => "toneRename",
        ChartProposalKind.ToneDelete => "toneDelete",
        ChartProposalKind.Operations => "steps",
        _ => "toneSlots"
    };

    // A scratch copy for a proposal that belongs to the whole project; Apply plans again on the live one.
    private static ChartProject ProjectCopy(ChartProject project) => ChartProjectCloner.Clone(project);

    private static IReadOnlyList<ToneGearProposal>? Gear(GearArg[]? gear) => gear is null
        ? null
        : [.. gear.Select(g => new ToneGearProposal(g.Slot, g.Gear, g.Knobs is null ? null : [.. g.Knobs.Select(k => new ToneKnobProposal(k.Knob, k.Value))], g.Remove))];

    private static FractionalPosition At(McpChartScope scope, string at) => scope.Grid.TryParse(at, out var position)
        ? position
        : throw new GridPositionException($"\"{at}\" is not a position on this chart's grid (measure.beat or measure.beat+n/d)");

    private sealed record Prepared(McpGrid Grid, ChartProject? Copy, ChartProposalRequest? Request, ChartProposalRejection? Refusal);

    private sealed class GridPositionException(string message) : Exception(message);
}
