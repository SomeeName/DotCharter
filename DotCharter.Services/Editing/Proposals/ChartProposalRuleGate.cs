using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Validation.Rules;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The second half of checking an anchor, fingering or chord-name proposal: it must pass the
///     inspector's OWN rules on a scratch copy of the level.
///     <para>
///         <b>Nothing is re-implemented here.</b> The plan is turned into the very action
///         <see cref="ChartSoundProposalApplier" /> will write, executed on the scratch level, and the
///         kind's production rules (<see cref="RulesFor" />) run before and after. A proposal that
///         ADDS a guarded finding anywhere its anchors reach is rejected; findings the chart already
///         had are not the proposal's fault. Ported from the AI chart pass's rule gate.
///     </para>
/// </summary>
public sealed class ChartProposalRuleGate
{
    /// <summary>The findings a proposal may not add: the capo floor and the neck (L02 L03), notes
    /// outside or without an anchor (L04 L05), fingers vs open and fretted strings (L06 L07), the index
    /// on the lowest fret (L08), the index finger on the anchor fret (E04), a barre over open strings
    /// (I45), the shape/anchor agreement (I46), the index above another finger (I44), an anchor inside
    /// a hand shape (I20, I21), an anchor on an unpitched slide's end (I47), a phrase with no anchor of
    /// its own (E06), a position shift into a pull-off (I42) and a finger change during a slide (I43).</summary>
    public static readonly IReadOnlySet<ArrangementIssueType> Guarded = new HashSet<ArrangementIssueType>
    {
        ArrangementIssueType.AnchorOnOrBelowCapo,
        ArrangementIssueType.AnchorTopFretTooHigh,
        ArrangementIssueType.NoteWithoutAnchor,
        ArrangementIssueType.NoteOutsideAnchorRange,
        ArrangementIssueType.FingerSetForOpenString,
        ArrangementIssueType.FingerMissingOnFrettedString,
        ArrangementIssueType.FirstFingerNotOnLowestFret,
        ArrangementIssueType.IndexFingerNotOnAnchorFret,
        ArrangementIssueType.BarreOverOpenStrings,
        ArrangementIssueType.FingeringAnchorMismatch,
        ArrangementIssueType.PossiblyWrongChordFingering,
        ArrangementIssueType.AnchorInsideHandShape,
        ArrangementIssueType.AnchorInsideHandShapeAtPhraseBoundary,
        ArrangementIssueType.AnchorCloseToUnpitchedSlide,
        ArrangementIssueType.AnchorMissingAtPhraseStart,
        ArrangementIssueType.PositionShiftIntoPullOff,
        ArrangementIssueType.FingerChangeDuringSlide,
    };

    private static readonly IArrangementRule[] FingerRules =
    [
        new CapoAnchorRangeRule(),
        new ChordRule(),
        new HandShapeRule(),
        new IndexFingerAnchorRule(),
        new TemplateAndOverlapRule(),
    ];

    private static readonly IArrangementRule[] AnchorRules =
    [
        .. FingerRules,
        new AnchorRule(),
        new NoteRule(),
        new PhraseAnchorRule(),
    ];

    private readonly IArrangementRule[] _rules;
    private readonly Arrangement _scratch;
    private readonly ChartLevel _level;
    private readonly IList<BeatMarker> _beats;
    private readonly IFingeringGenerationService _fingering;

    /// <summary>Copies <paramref name="level" /> of <paramref name="arrangement" /> into a one-level
    /// scratch arrangement. The originals are never touched.</summary>
    public ChartProposalRuleGate(Arrangement arrangement, ChartLevel level, IList<BeatMarker> beats,
        IFingeringGenerationService fingering, ChartProposalKind kind)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(level);
        var index = arrangement.Levels.IndexOf(level);
        if (index < 0) throw new ArgumentException("The level is not one of the arrangement's.", nameof(level));
        _scratch = ChartProjectCloner.CloneArrangement(arrangement);
        _level = _scratch.Levels[index];
        _scratch.Levels.Clear();
        _scratch.Levels.Add(_level);
        _beats = beats ?? throw new ArgumentNullException(nameof(beats));
        _fingering = fingering ?? throw new ArgumentNullException(nameof(fingering));
        _rules = [.. RulesFor(kind)];
    }

    /// <summary>The production rules the gate runs for <paramref name="kind" />.</summary>
    public static IReadOnlyList<IArrangementRule> RulesFor(ChartProposalKind kind) =>
        kind == ChartProposalKind.Anchors ? AnchorRules : FingerRules;

    /// <summary>Applies <paramref name="plan" /> to the scratch level and keeps it when it adds no
    /// guarded finding; otherwise undoes it and says which codes it added.</summary>
    public bool TryAccept(ChartSoundPlan plan, out ChartProposalRejection? rejection)
    {
        ArgumentNullException.ThrowIfNull(plan);
        rejection = null;
        var before = Findings();
        var action = ChartSoundProposalApplier.Build(_scratch, _level, [plan], _fingering, out _, checkGuards: false);
        if (action is null) return true;
        action.Execute();
        List<ArrangementIssue> after;
        try
        {
            after = Findings();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            action.Undo();
            rejection = new(ChartProposalRejectionCodes.Rules, "the chart checks could not run on this proposal: " + ex.Message, plan.Start);
            return false;
        }

        var (fromMs, toMs) = Reach(plan);
        var counted = Count(before, fromMs, toMs);
        var added = Count(after, fromMs, toMs).Where(kv => kv.Value > counted.GetValueOrDefault(kv.Key))
            .Select(kv => kv.Key).ToList();
        if (added.Count == 0) return true;
        action.Undo();
        var codes = string.Join(" ", added.Select(k => k.Code).Distinct().OrderBy(c => c, StringComparer.Ordinal));
        rejection = new(ChartProposalRejectionCodes.Rules, $"the proposal adds {added.Count} chart finding(s): {codes}", plan.Start);
        return false;
    }

    private (double From, double To) Reach(ChartSoundPlan plan)
    {
        var from = plan.Start.GetPositionMs(_beats) - 0.5;
        if (plan.End is not { } end) return (from, double.MaxValue);
        var next = _level.Anchors.Where(a => a.Position >= end).OrderBy(a => a.Position).FirstOrDefault();
        return (from, next is null ? double.MaxValue : next.Position.GetPositionMs(_beats) - 0.5);
    }

    private static Dictionary<(string Code, long Ms, int String), int> Count(List<ArrangementIssue> issues,
        double fromMs, double toMs)
    {
        var counts = new Dictionary<(string, long, int), int>();
        foreach (var issue in issues)
        {
            if (issue.TimeMs is not { } ms || ms < fromMs || ms >= toMs) continue;
            var key = (issue.Code, (long)Math.Round(ms), issue.StringIndex ?? -1);
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }

        return counts;
    }

    private List<ArrangementIssue> Findings()
    {
        var context = ArrangementValidationContext.Build(_scratch, _beats, null);
        var issues = new List<ArrangementIssue>();
        foreach (var rule in _rules) rule.Validate(context, issues);
        issues.RemoveAll(i => !Guarded.Contains(i.Type));
        return issues;
    }
}
