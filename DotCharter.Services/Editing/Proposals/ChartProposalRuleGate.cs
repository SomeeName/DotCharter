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
    /// its own (E06), a position shift into a pull-off (I42), a finger change during a slide (I43) and an unplayable grip
    /// (D114 to D117), a pitched slide with no FHP shift at its end (D123), a ring-and-pinky run under a hand that sits too
    /// low (D124) and an FHP change that does nothing for the hand (D125 to D127).</summary>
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
        ArrangementIssueType.GripBarreOverLowerFret,
        ArrangementIssueType.GripCrossedFingers,
        ArrangementIssueType.GripFingerOnTwoFrets,
        ArrangementIssueType.GripStretchTooWide,
        ArrangementIssueType.PitchedSlideWithoutFhpShift,
        ArrangementIssueType.FingerRunOffIndex,
        ArrangementIssueType.FhpWidthOnlyChange,
        ArrangementIssueType.FhpRepeated,
        ArrangementIssueType.FhpOneFretBounce,
    };

    private static readonly IArrangementRule[] FingerRules =
    [
        new CapoAnchorRangeRule(),
        new ChordRule(),
        new HandShapeRule(),
        new IndexFingerAnchorRule(),
        new GripPlayabilityRule(),
        new SlideHandShiftRule(),
        new FingerRunRule(),
        new FhpChangeRule(),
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
    private readonly List<ClearedFinding> _cleared = [];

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

    /// <summary>The guarded findings the accepted plans clear: there before, gone after, within the plan's reach.</summary>
    public IReadOnlyList<ClearedFinding> Cleared => _cleared;

    /// <summary>The production rules the gate runs for <paramref name="kind" />.</summary>
    public static IReadOnlyList<IArrangementRule> RulesFor(ChartProposalKind kind) =>
        kind == ChartProposalKind.Anchors ? AnchorRules : FingerRules;

    /// <summary>Applies <paramref name="plan" /> to the scratch level and keeps it when it adds no
    /// guarded finding; otherwise undoes it and adds one rejection per finding it added to
    /// <paramref name="rejections" />, each at the finding's own place (the note, the hand shape, the anchor).</summary>
    public bool TryAccept(ChartSoundPlan plan, List<ChartProposalRejection> rejections)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(rejections);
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
            rejections.Add(new(ChartProposalRejectionCodes.Rules, "the chart checks could not run on this proposal: " + ex.Message, plan.Start));
            return false;
        }

        var (fromMs, toMs) = Reach(plan);
        var counted = Count(before, fromMs, toMs);
        var added = Count(after, fromMs, toMs).Where(kv => kv.Value > counted.GetValueOrDefault(kv.Key))
            .OrderBy(kv => kv.Key.Ms).ThenBy(kv => kv.Key.Code, StringComparer.Ordinal).ThenBy(kv => kv.Key.String).ToList();
        if (added.Count == 0)
        {
            AddCleared(before, Count(after, fromMs, toMs), fromMs, toMs);
            return true;
        }

        action.Undo();
        foreach (var (key, count) in added)
        {
            var on = key.String >= 0 ? $" on string {key.String}" : "";
            var row = new ChartProposalRejection(ChartProposalRejectionCodes.Rules, $"it adds chart finding {key.Code}{on}",
                TimelineMath.PositionFromMs(key.Ms, _beats))
            {
                Finding = key.Code
            };
            for (var i = counted.GetValueOrDefault(key); i < count; i++) rejections.Add(row);
        }

        return false;
    }

    // The findings in reach that were there before and have no match after, each as it stood (its text is the rule's own).
    private void AddCleared(List<ArrangementIssue> before, Dictionary<(string Code, long Ms, int String), int> after, double fromMs, double toMs)
    {
        var left = new Dictionary<(string Code, long Ms, int String), int>(after);
        var rows = new List<(double Ms, ClearedFinding Row)>();
        foreach (var issue in before)
        {
            if (issue.TimeMs is not { } ms || ms < fromMs || ms >= toMs) continue;
            var key = (issue.Code, (long)Math.Round(ms), issue.StringIndex ?? -1);
            if (left.GetValueOrDefault(key) > 0)
            {
                left[key]--;
                continue;
            }

            rows.Add((ms, new ClearedFinding(issue.Code, TimelineMath.PositionFromMs(ms, _beats), issue.Message)));
        }

        _cleared.AddRange(rows.OrderBy(r => r.Ms).ThenBy(r => r.Row.Code, StringComparer.Ordinal).Select(r => r.Row));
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
