using DotCharter.Services.Editing.Proposals;
using DotCharter.Tone.Diagnostics;
using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Logging;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The proposal tools. A proposal is read off the live chart on the UI thread (the arrangement,
///     its revision, a scratch copy), then checked off the UI thread by <see cref="ChartProposalHost" />,
///     one at a time. The answer is at once: <c>held</c> with an id, or <c>rejected</c> with
///     <c>{code, reason, at}</c> rows. Nothing here writes the chart; only the charter applies.
/// </summary>
internal sealed class McpProposalTools(ChartProposalHost host, IUiDispatcher ui, IMcpOpenChart chart, IAppLogger? logger = null)
{
    private readonly SemaphoreSlim _queue = new(1, 1);

    public Task<object> AnchorsAsync(string source, ProposeAnchorsArgs a) =>
        ProposeAsync(source, ChartProposalKind.Anchors, a.Arrangement, a.ArrangementName, a.Revision, a.Level, (scope, request) => request with
        {
            Start = At(scope, a.Start),
            End = a.End is null ? null : At(scope, a.End),
            Anchors = [.. a.Anchors.Select(x => new ProposalAnchor(At(scope, x.At), x.Fret, x.Width))],
            Notes = [.. a.Notes.Select(x => new ProposalNote(At(scope, x.At), x.String, x.Fret))],
            Chords = [.. a.Chords.Select(x => new ProposalChord(At(scope, x.At), x.Frets))]
        });

    public Task<object> FingeringAsync(string source, ProposeFingeringArgs a) =>
        ProposeAsync(source, ChartProposalKind.Fingering, a.Arrangement, a.ArrangementName, a.Revision, a.Level, (scope, request) => request with
        {
            Chords = [.. a.Chords.Select(x => new ProposalChord(At(scope, x.At), x.Frets, x.Fingers))]
        });

    public Task<object> ChordNamesAsync(string source, ProposeChordNamesArgs a) =>
        ProposeAsync(source, ChartProposalKind.ChordNames, a.Arrangement, a.ArrangementName, a.Revision, a.Level, (scope, request) => request with
        {
            Chords = [.. a.Chords.Select(x => new ProposalChord(At(scope, x.At), x.Frets, Name: x.Name))]
        });

    public Task<object> StructureAsync(string source, ProposeStructureArgs a) =>
        ProposeAsync(source, ChartProposalKind.Structure, a.Arrangement, a.ArrangementName, a.Revision, null, (scope, request) => request with
        {
            Structure = [.. a.Changes.Select(x => new ChartStructureChange(x.Op, x.Kind,
                x.From is null ? null : At(scope, x.From), x.OldName, x.To is null ? null : At(scope, x.To), x.Name))]
        });

    public Task<object> ToneAsync(string source, ProposeToneArgs a) => ProposeToneAsync(source, ChartProposalKind.ToneCreate,
        new ToneProposalRequest(a.Key) { Name = a.Name, VolumeDb = a.VolumeDb, Descriptors = a.Descriptors, Gear = Gear(a.Gear) });

    public Task<object> ToneEditAsync(string source, ProposeToneEditArgs a) => ProposeToneAsync(source, ChartProposalKind.ToneEdit,
        new ToneProposalRequest(a.Key)
        {
            Revision = a.Revision, Name = a.Name, VolumeDb = a.VolumeDb, Descriptors = a.Descriptors, Gear = Gear(a.Gear)
        });

    public Task<object> ToneRenameAsync(string source, ProposeToneRenameArgs a) => ProposeToneAsync(source, ChartProposalKind.ToneRename,
        new ToneProposalRequest(a.Key) { Revision = a.Revision, NewKey = a.NewKey });

    public Task<object> ToneDeleteAsync(string source, ProposeToneDeleteArgs a) => ProposeToneAsync(source, ChartProposalKind.ToneDelete,
        new ToneProposalRequest(a.Key) { Revision = a.Revision });

    public Task<object> ToneSlotsAsync(string source, ProposeToneSlotsArgs a) =>
        ProposeAsync(source, ChartProposalKind.ToneSlots, a.Arrangement, a.ArrangementName, a.Revision, null, (_, request) => request with
        {
            Tone = new ToneProposalRequest("") { Slots = new ToneSlotsProposal(a.Base, a.A, a.B, a.C, a.D) }
        });

    public Task<object> ListAsync(string source) => ui.InvokeAsync<object>(() =>
    {
        var project = McpChartScope.RequireProject(chart);
        var grid = new McpGrid(project.Beats);
        var rows = host.List(source).Select(p => new
        {
            id = p.Id,
            kind = Kind(p.Kind),
            status = p.Status.ToString().ToLowerInvariant(),
            arrangement = p.Kind.IsProjectTone() ? (int?)null : p.ArrangementIndex,
            arrangementName = p.Kind.IsProjectTone() ? null : p.ArrangementName,
            level = p.Kind.IsTone() ? (int?)null : p.LevelIndex,
            tone = p.Kind.IsProjectTone() ? p.Tone?.Subject : null,
            from = p.Kind == ChartProposalKind.Anchors ? grid.Spell(p.Start) : null,
            to = p.End is { } end ? grid.Spell(end) : null,
            changes = p.ChangeCount,
            staleReason = p.StaleReason,
            outOfDate = host.OutOfDateReason(p.Id, project)
        }).ToList();
        return new { projectId = project.ProjectId, proposals = rows };
    });

    public object Withdraw(string source, WithdrawArgs a) => host.Withdraw(source, a.Id)
        ? new { id = a.Id, withdrawn = true }
        : new { id = a.Id, withdrawn = false, reason = "none of your held or stale proposals has that id; call list_proposals" };

    private async Task<object> ProposeAsync(string source, ChartProposalKind kind, int index, string name, long revision, int? level,
        Func<McpChartScope, ChartProposalRequest, ChartProposalRequest> build)
    {
        var prepared = await ui.InvokeAsync(() => Prepare(source, kind, index, name, revision, level, build));
        return await SubmitAsync(source, kind, prepared);
    }

    // A tone belongs to the project, so there is no arrangement or grid position; the planner compares the tone's own revision.
    private async Task<object> ProposeToneAsync(string source, ChartProposalKind kind, ToneProposalRequest tone)
    {
        var prepared = await ui.InvokeAsync(() =>
        {
            var project = McpChartScope.RequireProject(chart);
            return new Prepared(new McpGrid(project.Beats), ChartProjectCloner.Clone(project),
                new ChartProposalRequest(source, kind, -1, "", 0) { Tone = tone }, null);
        });
        return await SubmitAsync(source, kind, prepared);
    }

    private async Task<object> SubmitAsync(string source, ChartProposalKind kind, Prepared prepared)
    {
        if (prepared.Refusal is { } refusal) return Answer(prepared.Grid, Logged(source, kind, ChartProposalVerdict.Refused(refusal)));

        await _queue.WaitAsync();
        try
        {
            return Answer(prepared.Grid, Logged(source, kind, host.Propose(prepared.Copy!, prepared.Request!)));
        }
        finally
        {
            _queue.Release();
        }
    }

    private Prepared Prepare(string source, ChartProposalKind kind, int index, string name, long revision, int? level,
        Func<McpChartScope, ChartProposalRequest, ChartProposalRequest> build)
    {
        var scope = McpChartScope.Open(chart, index, name, level);
        if (scope.Revision != revision)
        {
            return new Prepared(scope.Grid, null, null, new ChartProposalRejection(ChartProposalRejectionCodes.StaleRevision,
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
        return new Prepared(scope.Grid, copy, request with { Revision = copy.Arrangements[index].GetRevision() }, null);
    }

    /// <summary>Logs a proposal's verdict: id, kind and the rejection codes, never the chart's contents.</summary>
    private ChartProposalVerdict Logged(string source, ChartProposalKind kind, ChartProposalVerdict verdict)
    {
        if (logger is null) return verdict;
        logger.Info(AppLogCategory.Mcp, verdict.Proposal is { } held
            ? $"Proposal {held.Id} from '{source}': {Kind(kind)}, held, {held.ChangeCount} change(s)."
            : $"Proposal from '{source}': {Kind(kind)}, rejected ({string.Join(", ", verdict.Rejections.Select(r => r.Code).Distinct())}).");
        return verdict;
    }

    private static object Answer(McpGrid grid, ChartProposalVerdict verdict) => verdict.Proposal is { } held
        ? new { status = "held", id = held.Id, kind = Kind(held.Kind), changes = held.ChangeCount }
        : new
        {
            status = "rejected",
            rejections = verdict.Rejections.Select(r => new { code = r.Code, reason = r.Reason, at = r.At is { } at ? grid.Spell(at) : null }).ToList()
        };

    private static string Kind(ChartProposalKind kind) => kind switch
    {
        ChartProposalKind.Anchors => "anchors",
        ChartProposalKind.Fingering => "fingering",
        ChartProposalKind.ChordNames => "chordNames",
        ChartProposalKind.Structure => "structure",
        ChartProposalKind.ToneCreate => "tone",
        ChartProposalKind.ToneEdit => "toneEdit",
        ChartProposalKind.ToneRename => "toneRename",
        ChartProposalKind.ToneDelete => "toneDelete",
        _ => "toneSlots"
    };

    private static IReadOnlyList<ToneGearProposal>? Gear(GearArg[]? gear) => gear is null
        ? null
        : [.. gear.Select(g => new ToneGearProposal(g.Slot, g.Gear, g.Knobs is null ? null : [.. g.Knobs.Select(k => new ToneKnobProposal(k.Knob, k.Value))], g.Remove))];

    private static FractionalPosition At(McpChartScope scope, string at) => scope.Grid.TryParse(at, out var position)
        ? position
        : throw new GridPositionException($"\"{at}\" is not a position on this chart's grid (measure.beat or measure.beat+n/d)");

    private sealed record Prepared(McpGrid Grid, ChartProject? Copy, ChartProposalRequest? Request, ChartProposalRejection? Refusal);

    private sealed class GridPositionException(string message) : Exception(message);
}
