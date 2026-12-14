using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Validation.Rules;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>A fingering to try: the grip (a template id, or its frets, one per string) and one finger per string, -1 for none.</summary>
public sealed record PlayabilityFingering(int? TemplateId, IReadOnlyList<int>? TemplateFrets, IReadOnlyList<int> Fingers);

/// <summary>A plan to score: anchors for the range, fingerings for its grips, or neither for the chart as it is.</summary>
public sealed record PlayabilityCandidate(IReadOnlyList<ProposalAnchor>? Anchors, IReadOnlyList<PlayabilityFingering>? Fingerings);

/// <summary>A grip in the range no hand can play (D114 to D117): the template, where it is first used, the fault.</summary>
public sealed record PlayabilityConflict(string Code, int TemplateId, FractionalPosition At, GripFault Fault);

/// <summary>
///     One candidate's score; lower is easier. Null <see cref="Score" /> means the candidate was refused, with the
///     same rows its proposal would get in <see cref="Rejections" />. <see cref="Bass" /> says the hand was measured the
///     bass way (<see cref="BassHandWalk" />).
/// </summary>
public sealed record PlayabilityScore(
    double? Score,
    int Shifts,
    int FretsMoved,
    int LargestStretch,
    FractionalPosition? LargestStretchAt,
    int OverStretch,
    IReadOnlyList<PlayabilityConflict> Conflicts,
    IReadOnlyList<ArrangementIssue> Findings,
    IReadOnlyList<ChartProposalRejection> Rejections,
    bool Bass = false);

/// <summary>
///     Scores anchor and fingering plans over a range without proposing anything. The plan is checked by the
///     proposals' own validators (<see cref="ChartAnchorProposalValidator" />, <see cref="ChartChordProposalValidator" />),
///     written on a one-level copy the way <see cref="ChartProposalRuleGate" /> does, and read back:
///     <list type="bullet">
///         <item>hand movement: how often the anchor fret changes and by how many frets in all; the FHP generator only
///         plants a new anchor when the one in force cannot reach, and its smoothing removes the rest;</item>
///         <item>stretch: how wide the hand opens under each anchor, and how far past the generator's own limit for that
///         spot on the neck (<see cref="HandModel.Reach" />);</item>
///         <item>conflicts: the grips <see cref="GripPlayability" /> faults, the check the fingering generator never
///         breaks;</item>
///         <item>findings: the rules the proposal gate guards, run over the range.</item>
///     </list>
///     In bass mode (a bass arrangement, unless the caller says otherwise) hand movement is the bass hand's instead:
///     one finger per fret, slaps on the index, the same finger through a slide (<see cref="BassHandWalk" />).
///     The live chart is never touched.
/// </summary>
public static class ChartPlayabilityScorer
{
    /// <summary>Score per anchor change, on top of one per fret moved.</summary>
    public const double ShiftWeight = 2;

    /// <summary>Score per fret the hand opens past the generator's limit.</summary>
    public const double OverStretchWeight = 3;

    /// <summary>Score per unplayable grip.</summary>
    public const double ConflictWeight = 10;

    /// <summary>Score per other guarded finding in the range.</summary>
    public const double FindingWeight = 5;

    private static readonly HashSet<string> GripCodes =
    [
        ArrangementIssueType.GripBarreOverLowerFret.GetCode(),
        ArrangementIssueType.GripCrossedFingers.GetCode(),
        ArrangementIssueType.GripFingerOnTwoFrets.GetCode(),
        ArrangementIssueType.GripStretchTooWide.GetCode()
    ];

    /// <summary>
    ///     Scores <paramref name="candidate" /> over <c>[start, end)</c> (null end: to the chart's end) of level
    ///     <paramref name="levelIndex" />. An empty candidate scores the chart as it is. <paramref name="bass" /> picks the
    ///     bass hand; null picks it for a bass arrangement.
    /// </summary>
    public static PlayabilityScore Score(Arrangement arrangement, int levelIndex, IList<BeatMarker> beats, FractionalPosition start,
        FractionalPosition? end, PlayabilityCandidate candidate, IFingeringGenerationService fingering, bool? bass = null)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(beats);
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(fingering);
        var scratch = ChartProjectCloner.CloneArrangement(arrangement, retainIdentities: true);
        var level = scratch.Levels[levelIndex];
        scratch.Levels.Clear();
        scratch.Levels.Add(level);
        var rejections = new List<ChartProposalRejection>();
        var fingered = Positions(candidate.Fingerings, scratch, level, start, end, rejections);
        if (candidate.Anchors is { } anchors) PlanAnchors(scratch, level, start, end, anchors, fingering, rejections);
        if (rejections.Count == 0 && fingered.Count > 0) PlanFingers(scratch, level, fingered, fingering, rejections);
        var asBass = bass ?? ArrangementInstrument.IsBassPart(arrangement);
        return rejections.Count > 0 ? Refused(rejections, asBass) : Read(scratch, level, beats, start, end, asBass);
    }

    private static PlayabilityScore Refused(List<ChartProposalRejection> rejections, bool bass) =>
        new(null, 0, 0, 0, null, 0, [], [], rejections, bass);

    private static void PlanAnchors(Arrangement scratch, ChartLevel level, FractionalPosition start, FractionalPosition? end,
        IReadOnlyList<ProposalAnchor> anchors, IFingeringGenerationService fingering, List<ChartProposalRejection> rejections)
    {
        var span = new ChartSoundPlan(start, end, null, []);
        anchors = FromAnchorInForce(level, start, anchors);
        var strings = ChartSoundFacts.StringCount(scratch);
        var templates = scratch.ChordTemplates.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        var request = new ChartProposalRequest("score", ChartProposalKind.Anchors, 0, scratch.Name, 0)
        {
            Start = start,
            End = end,
            Anchors = anchors,
            Notes = ChartSoundFacts.NotesIn(level, span),
            Chords = [.. level.Chords.Where(c => span.Contains(c.Position)).DistinctBy(c => c.Position)
                .Select(c => new ProposalChord(c.Position, templates.TryGetValue(c.TemplateId, out var t) ? ChartSoundFacts.FretArray(t, strings) : []))]
        };
        Run(scratch, level, request, fingering, rejections);
    }

    // A candidate whose first anchor comes after the range start keeps the anchor already in force there: it is
    // restated at the start, as the proposal validator wants, so a candidate only has to name the anchors it changes.
    internal static IReadOnlyList<ProposalAnchor> FromAnchorInForce(ChartLevel level, FractionalPosition start, IReadOnlyList<ProposalAnchor> anchors)
    {
        if (anchors.Count > 0 && anchors[0].Position <= start) return anchors;
        return level.Anchors.Where(a => a.Position <= start).OrderBy(a => a.Position).LastOrDefault() is { } inForce
            ? [new ProposalAnchor(start, inForce.Fret, inForce.Width), .. anchors]
            : anchors;
    }

    // The chords each fingering names, read before the anchors move: the anchors' follower may repoint them to new templates.
    private static List<ProposalChord> Positions(IReadOnlyList<PlayabilityFingering>? fingerings, Arrangement scratch, ChartLevel level,
        FractionalPosition start, FractionalPosition? end, List<ChartProposalRejection> rejections)
    {
        if (fingerings is null) return [];
        var strings = ChartSoundFacts.StringCount(scratch);
        var chords = new List<ProposalChord>();
        foreach (var f in fingerings)
        {
            var ids = scratch.ChordTemplates.Where(t => f.TemplateId is { } id
                    ? t.Id == id
                    : f.TemplateFrets is { } frets && ChartSoundFacts.FretArray(t, strings).SequenceEqual(frets))
                .Select(t => t.Id).ToHashSet();
            var found = level.Chords.Where(c => ids.Contains(c.TemplateId) && c.Position >= start && (end is null || c.Position < end))
                .Select(c => c.Position).Distinct().ToList();
            if (found.Count == 0)
            {
                rejections.Add(new(ChartProposalRejectionCodes.UnknownSound, "no chord in the range uses this grip", start));
                continue;
            }

            chords.AddRange(found.Select(at => new ProposalChord(at, [], f.Fingers)));
        }

        return chords;
    }

    private static void PlanFingers(Arrangement scratch, ChartLevel level, List<ProposalChord> fingered,
        IFingeringGenerationService fingering, List<ChartProposalRejection> rejections)
    {
        var strings = ChartSoundFacts.StringCount(scratch);
        var templates = scratch.ChordTemplates.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        var request = new ChartProposalRequest("score", ChartProposalKind.Fingering, 0, scratch.Name, 0)
        {
            Chords = [.. fingered.DistinctBy(c => c.Position).Select(c => c with
            {
                Frets = level.Chords.First(x => x.Position == c.Position) is { } chord && templates.TryGetValue(chord.TemplateId, out var t)
                    ? ChartSoundFacts.FretArray(t, strings)
                    : []
            })]
        };
        Run(scratch, level, request, fingering, rejections);
    }

    // A plan the chart already has is not a fault here: the candidate scores as the chart.
    private static void Run(Arrangement scratch, ChartLevel level, ChartProposalRequest request, IFingeringGenerationService fingering,
        List<ChartProposalRejection> rejections)
    {
        var found = new List<ChartProposalRejection>();
        var planned = request.Kind == ChartProposalKind.Anchors
            ? ChartAnchorProposalValidator.TryPlan(request, scratch, level, out var plan, found)
            : ChartChordProposalValidator.TryPlan(request, scratch, level, out plan, found);
        rejections.AddRange(found.Where(r => r.Code != ChartProposalRejectionCodes.NoChange));
        if (!planned || plan is null) return;
        ChartSoundProposalApplier.Build(scratch, level, [plan], fingering, out _, checkGuards: false)?.Execute();
    }

    private static PlayabilityScore Read(Arrangement scratch, ChartLevel level, IList<BeatMarker> beats, FractionalPosition start,
        FractionalPosition? end, bool bass)
    {
        bool Inside(FractionalPosition p) => p >= start && (end is null || p < end);
        var (shifts, moved) = bass ? BassHandWalk.Movement(scratch, level, start, Inside) : Movement(level, start, Inside);
        var (widest, widestAt, over) = Stretch(scratch, level, Inside);
        var conflicts = Conflicts(scratch, level, Inside);
        var findings = Findings(scratch, beats, start, end);
        var score = moved + (ShiftWeight * shifts) + (OverStretchWeight * over) + (ConflictWeight * conflicts.Count) +
                    (FindingWeight * findings.Count(f => !GripCodes.Contains(f.Code)));
        return new PlayabilityScore(score, shifts, moved, widest, widestAt, over, conflicts, findings, [], bass);
    }

    // Every change of anchor fret from the one in force at the start through the range.
    internal static (int Shifts, int Moved) Movement(ChartLevel level, FractionalPosition start, Func<FractionalPosition, bool> inside)
    {
        var frets = level.Anchors.Where(a => inside(a.Position)).OrderBy(a => a.Position).Select(a => a.Fret).ToList();
        if (level.Anchors.Where(a => a.Position < start).MaxBy(a => a.Position) is { } before) frets.Insert(0, before.Fret);
        var (shifts, moved) = (0, 0);
        for (var i = 1; i < frets.Count; i++)
        {
            if (frets[i] == frets[i - 1]) continue;
            shifts++;
            moved += Math.Abs(frets[i] - frets[i - 1]);
        }

        return (shifts, moved);
    }

    // How wide the hand opens under each anchor: its own width, widened to every fretted sound played while it holds.
    internal static (int Widest, FractionalPosition? At, int Over) Stretch(Arrangement scratch, ChartLevel level,
        Func<FractionalPosition, bool> inside)
    {
        var templates = scratch.ChordTemplates.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        var sounds = level.Notes.Where(n => inside(n.Position) && n.Fret > scratch.Capo).Select(n => (n.Position, n.Fret))
            .Concat(level.Chords.Where(c => inside(c.Position) && templates.ContainsKey(c.TemplateId))
                .SelectMany(c => templates[c.TemplateId].Frets.Values.Where(f => f > scratch.Capo).Select(f => (c.Position, Fret: f))));
        var spans = new Dictionary<FretAnchor, (int Low, int High)>();
        foreach (var (at, fret) in sounds)
        {
            if (ArrangementValidationContext.FindActiveAnchor(level, at) is not { } anchor) continue;
            var (low, high) = spans.GetValueOrDefault(anchor, (anchor.Fret, anchor.Fret + anchor.Width - 1));
            spans[anchor] = (Math.Min(low, fret), Math.Max(high, fret));
        }

        foreach (var anchor in level.Anchors.Where(a => inside(a.Position) && !spans.ContainsKey(a)))
            spans[anchor] = (anchor.Fret, anchor.Fret + anchor.Width - 1);
        var (widest, widestAt, over) = (0, (FractionalPosition?)null, 0);
        foreach (var (anchor, (low, high)) in spans.OrderBy(s => s.Key.Position))
        {
            var reach = high - low + 1;
            over += Math.Max(0, reach - HandModel.Reach(low));
            if (reach > widest) (widest, widestAt) = (reach, anchor.Position);
        }

        return (widest, widestAt, over);
    }

    // One row per grip and kind of fault, at the grip's first use in the range, as GripPlayabilityRule words it.
    private static List<PlayabilityConflict> Conflicts(Arrangement scratch, ChartLevel level, Func<FractionalPosition, bool> inside)
    {
        var templates = scratch.ChordTemplates.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        var uses = level.Chords.Where(c => inside(c.Position)).Select(c => (c.Position, c.TemplateId))
            .Concat(level.HandShapes.Where(h => inside(h.Position)).Select(h => (h.Position, h.TemplateId)))
            .Where(u => templates.ContainsKey(u.TemplateId))
            .GroupBy(u => u.TemplateId).Select(g => (Id: g.Key, At: g.Min(u => u.Position))).OrderBy(u => u.At);
        var rows = new List<PlayabilityConflict>();
        foreach (var (id, at) in uses)
        {
            foreach (var fault in GripPlayability.Faults(templates[id], scratch.Capo).DistinctBy(f => f.Kind))
                rows.Add(new PlayabilityConflict(GripPlayabilityRule.Describe(fault).Type.GetCode(), id, at, fault));
        }

        return rows;
    }

    // The proposal gate's guarded rules over the copy, kept where they fall in the range.
    private static List<ArrangementIssue> Findings(Arrangement scratch, IList<BeatMarker> beats, FractionalPosition start,
        FractionalPosition? end)
    {
        var context = ArrangementValidationContext.Build(scratch, beats, null);
        var issues = new List<ArrangementIssue>();
        foreach (var rule in ChartProposalRuleGate.RulesFor(ChartProposalKind.Anchors)) rule.Validate(context, issues);
        var from = start.GetPositionMs(beats) - 0.5;
        var to = end is { } e ? e.GetPositionMs(beats) - 0.5 : double.MaxValue;
        return [.. issues.Where(i => ChartProposalRuleGate.Guarded.Contains(i.Type) && i.TimeMs is { } ms && ms >= from && ms < to)
            .OrderBy(i => i.TimeMs).ThenBy(i => i.Code, StringComparer.Ordinal)];
    }
}
