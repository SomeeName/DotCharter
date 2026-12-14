namespace DotCharter.Services.Editing.Validation.Rules;

/// <summary>
///     The charter's own charting rules (Settings ▸ Charting rules, <see cref="ChartingRulesConfig" />), D118 to D122.
///     Each check runs only while its rule is on, and every rule is off by default. The rules are read from the config
///     on every run, so a Settings change applies at the next check; without a configuration service nothing is checked.
///     <list type="bullet">
///         <item>D118: a phrase with no section at its start. COUNT and END stand alone.</item>
///         <item>D119: a section that plays no note or chord on any level and is not called <c>noguitar</c>.</item>
///         <item>D120: an FHP shift (an anchor that changes fret or width) on no note or chord of its level and on no
///         phrase start: the shift belongs on the note the hand moves for.</item>
///         <item>D121: an FHP shift of one fret, except the two shifts of a one-fret move straight back, which D127
///         reports (<see cref="FhpChangeRule" />).</item>
///         <item>D122: a tone the arrangement uses with more pedals and racks than the charter's limit.</item>
///     </list>
///     Anchors are judged per level and reported once per position.
/// </summary>
public sealed class ChartingRulesRule : IArrangementRule
{
    private readonly IConfigurationService? _config;

    public ChartingRulesRule()
    {
    }

    public ChartingRulesRule(IConfigurationService config) => _config = config;

    public void Validate(ArrangementValidationContext context, ICollection<ArrangementIssue> issues)
    {
        if (_config?.LoadAppConfig().ChartingRules is not { } rules) return;
        if (rules.PhraseHasSection) CheckPhrasesHaveSections(context, issues);
        if (rules.EmptySectionIsNoguitar) CheckEmptySections(context, issues);
        if (rules.FhpShiftOnNote || rules.NoOneFretFhpShift) CheckShifts(context, rules, issues);
        if (rules.LimitToneEffects) CheckToneEffects(context, rules.EffectLimit, issues);
    }

    private static void CheckPhrasesHaveSections(ArrangementValidationContext context, ICollection<ArrangementIssue> issues)
    {
        var sections = SectionStarts(context.Arrangement).Select(s => s.Position).ToHashSet();
        foreach (var phrase in context.Phrases)
        {
            if (IsCountOrEnd(phrase.Name) || sections.Contains(phrase.Position)) continue;
            issues.Add(ArrangementIssues.Make(ArrangementIssueType.RulePhraseWithoutSection, "Validation_RulePhraseWithoutSection",
                phrase.Position.GetPositionMs(context.Beats), args: [phrase.Name]));
        }
    }

    private static void CheckEmptySections(ArrangementValidationContext context, ICollection<ArrangementIssue> issues)
    {
        var arrangement = context.Arrangement;
        var sounds = arrangement.Levels
            .SelectMany(l => l.Notes.Select(n => n.Position).Concat(l.Chords.Select(c => c.Position)))
            .Order()
            .ToList();
        // No sound at all is an empty arrangement, not an empty section.
        if (sounds.Count == 0) return;

        var sections = SectionStarts(arrangement);
        for (var i = 0; i < sections.Count; i++)
        {
            var (start, name) = sections[i];
            if (name.StartsWith("noguitar", StringComparison.OrdinalIgnoreCase)) continue;
            FractionalPosition? end = i + 1 < sections.Count ? sections[i + 1].Position : null;
            if (sounds.Any(at => at >= start && (end is not { } e || at < e))) continue;
            issues.Add(ArrangementIssues.Make(ArrangementIssueType.RuleEmptySectionNotNoguitar, "Validation_RuleEmptySectionNotNoguitar",
                start.GetPositionMs(context.Beats), args: [name]));
        }
    }

    private static void CheckShifts(ArrangementValidationContext context, ChartingRulesConfig rules, ICollection<ArrangementIssue> issues)
    {
        var offNote = new HashSet<FractionalPosition>();
        var oneFret = new HashSet<FractionalPosition>();
        foreach (var level in context.Arrangement.Levels)
        {
            if (level.Anchors.Count < 2) continue;
            var sounds = level.Notes.Select(n => n.Position).Concat(level.Chords.Select(c => c.Position)).ToHashSet();
            // Where a pitched slide lands is where the hand arrives, so a shift there is on purpose (D123 asks for it).
            sounds.UnionWith(level.Notes.Select(SlideHandShift.Of).Concat(level.Chords.Select(SlideHandShift.Of))
                .OfType<SlideHandShift.Slide>().Select(s => s.End));
            // A one-fret move straight back is D127's (FhpChangeRule): reported there once, not twice here.
            var bounces = rules.NoOneFretFhpShift ? FhpChangeRule.BounceShifts(context, level) : [];
            FretAnchor? previous = null;
            foreach (var anchor in level.Anchors.OrderBy(a => a.Position))
            {
                var before = previous;
                previous = anchor;
                if (before is null || (before.Fret == anchor.Fret && before.Width == anchor.Width)) continue;
                if (rules.NoOneFretFhpShift && Math.Abs(anchor.Fret - before.Fret) == 1 && !bounces.Contains(anchor.Position)
                    && oneFret.Add(anchor.Position))
                {
                    issues.Add(ArrangementIssues.Make(ArrangementIssueType.RuleOneFretFhpShift, "Validation_RuleOneFretFhpShift",
                        anchor.Position.GetPositionMs(context.Beats), anchor: anchor, args: [before.Fret, anchor.Fret]));
                }

                if (!rules.FhpShiftOnNote || sounds.Contains(anchor.Position)) continue;
                var ms = anchor.Position.GetPositionMs(context.Beats);
                if (context.IsOnPhraseBoundary(ms) || !offNote.Add(anchor.Position)) continue;
                issues.Add(ArrangementIssues.Make(ArrangementIssueType.RuleFhpShiftOffNote, "Validation_RuleFhpShiftOffNote",
                    ms, anchor: anchor, args: [anchor.Fret]));
            }
        }
    }

    private static void CheckToneEffects(ArrangementValidationContext context, int limit, ICollection<ArrangementIssue> issues)
    {
        if (context.Project is not { } project) return;
        var changes = context.Arrangement.ToneChanges.ToList();
        foreach (var tone in ToneConventionRule.UsedTones(project, context.Arrangement, changes))
        {
            if (ToneConventionRule.EffectCount(tone.Json) is not { } effects || effects <= limit) continue;
            issues.Add(ArrangementIssues.Make(ArrangementIssueType.RuleTooManyToneEffects, "Validation_RuleTooManyToneEffects",
                args: [tone.Key.Trim(), effects, limit]));
        }
    }

    // Every section marker, in time order, one per position.
    private static List<(FractionalPosition Position, string Name)> SectionStarts(Arrangement arrangement) =>
    [
        .. arrangement.EventPoints
            .Where(p => !string.IsNullOrWhiteSpace(p.Section))
            .GroupBy(p => p.Position)
            .Select(g => (g.Key, g.First().Section!.Trim()))
            .OrderBy(s => s.Key)
    ];

    private static bool IsCountOrEnd(string name) =>
        name.Equals("COUNT", StringComparison.OrdinalIgnoreCase) || name.Equals("END", StringComparison.OrdinalIgnoreCase);
}
