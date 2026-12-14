using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The <c>score_playability</c> read: candidate anchor and fingering plans over a measure range, each
///     scored by <see cref="ChartPlayabilityScorer" /> on a copy, next to the chart as it is. Nothing is proposed or held.
/// </summary>
internal static class McpPlayabilityTool
{
    /// <summary>The most candidates one call may score.</summary>
    public const int MaxCandidates = 8;

    public static async Task<object> ScoreAsync(IUiDispatcher ui, IMcpOpenChart chart, ScorePlayabilityArgs args)
    {
        if (args.Candidates.Length > MaxCandidates) throw new McpToolException($"give at most {MaxCandidates} candidates");
        var read = await ui.InvokeAsync(() =>
        {
            var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, args.Level);
            var (first, last) = scope.Measures(args.FromMeasure, args.ToMeasure);
            var start = new FractionalPosition(scope.Grid.MeasureStartBeat(first));
            FractionalPosition? end = last >= scope.Grid.MeasureCount ? null : new FractionalPosition(scope.Grid.MeasureEndBeat(last));
            var candidates = args.Candidates.Select(c => Candidate(scope, c)).ToList();
            return (scope, Arrangement: ChartProjectCloner.CloneArrangement(scope.Arrangement, retainIdentities: true), Beats: scope.Project.Beats.ToList(),
                start, end, candidates);
        });
        var fingering = new FingeringGenerationService();
        return await Task.Run(() =>
        {
            PlayabilityScore Score(PlayabilityCandidate c) =>
                ChartPlayabilityScorer.Score(read.Arrangement, read.scope.LevelIndex, read.Beats, read.start, read.end, c, fingering, args.Bass);
            var current = Score(new PlayabilityCandidate(null, null));
            return new Dictionary<string, object?>
            {
                ["projectId"] = read.scope.Project.ProjectId,
                ["arrangement"] = read.scope.ArrangementIndex,
                ["level"] = read.scope.LevelIndex,
                ["revision"] = read.scope.Revision,
                ["mode"] = current.Bass ? "bass" : "guitar",
                ["current"] = Row(read.scope.Grid, current),
                ["candidates"] = read.candidates.Select(c => Row(read.scope.Grid, Score(c))).ToList()
            };
        });
    }

    private static PlayabilityCandidate Candidate(McpChartScope scope, PlayabilityCandidateArg c) => new(
        c.Anchors?.Select(a => new ProposalAnchor(At(scope, a.At), a.Fret, a.Width ?? 4)).ToList(),
        c.Fingerings?.Select(f => f.TemplateId is null == f.TemplateFrets is null
            ? throw new McpToolException("give each fingering templateId or templateFrets, not both")
            : new PlayabilityFingering(f.TemplateId, f.TemplateFrets, f.Fingers)).ToList());

    private static FractionalPosition At(McpChartScope scope, string at) => scope.Grid.TryParse(at, out var position)
        ? position
        : throw new McpToolException($"\"{at}\" is not a position on this chart's grid (measure.beat or measure.beat+n/d)");

    private static object Row(McpGrid grid, PlayabilityScore s) => s.Score is null
        ? new
        {
            status = "rejected",
            rejections = s.Rejections.Select(r => new { code = r.Code, reason = r.Reason, at = r.At is { } at ? grid.Spell(at) : null })
        }
        : new
        {
            status = "scored",
            score = Math.Round(s.Score.Value, 2),
            shifts = s.Shifts,
            fretsMoved = s.FretsMoved,
            largestStretch = s.LargestStretch,
            largestStretchAt = s.LargestStretchAt is { } at ? grid.Spell(at) : null,
            overStretch = s.OverStretch,
            conflicts = s.Conflicts.Select(c => new
            {
                code = c.Code,
                templateId = c.TemplateId,
                at = grid.Spell(c.At),
                finger = c.Fault.Finger,
                fret = c.Fault.Fret,
                otherFinger = c.Fault.OtherFinger,
                otherFret = c.Fault.OtherFret
            }),
            findings = s.Findings.Select(f => new { code = f.Code, ms = f.TimeMs, @string = f.StringIndex })
        };
}

/// <summary>An FHP anchor to try: where it starts, its fret and its width (4 when left out).</summary>
internal sealed record PlayabilityAnchorArg(string At, int Fret, int? Width = null);

/// <summary>Fingers to try (one per string, -1 for none) on a grip named by its template id or its frets.</summary>
internal sealed record PlayabilityFingeringArg(int[] Fingers, int? TemplateId = null, int[]? TemplateFrets = null);

/// <summary>One plan to score: anchors that replace the range's, fingerings for its grips, or neither for the chart as it is.</summary>
internal sealed record PlayabilityCandidateArg(PlayabilityAnchorArg[]? Anchors = null, PlayabilityFingeringArg[]? Fingerings = null);

/// <summary>
///     score_playability: candidates over measures <c>fromMeasure</c> to <c>toMeasure</c> (1-based, inclusive). <c>bass</c>
///     picks the bass hand (true) or the guitar hand (false); left out, a bass arrangement gets the bass hand.
/// </summary>
internal sealed record ScorePlayabilityArgs(
    int Arrangement,
    string ArrangementName,
    int FromMeasure,
    int ToMeasure,
    PlayabilityCandidateArg[] Candidates,
    int? Level = null,
    bool? Bass = null);
