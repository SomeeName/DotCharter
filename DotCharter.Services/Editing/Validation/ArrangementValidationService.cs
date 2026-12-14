using DotCharter.Services.Editing.Tempo.Estimate;
using DotCharter.Services.Editing.Validation.Rules;

namespace DotCharter.Services.Editing.Validation;

/// <summary>
///     Orchestrates a set of <see cref="IArrangementRule"/> implementations to
///     validate an arrangement. The service itself has no rule logic — each
///     category (phrases / notes / chords / anchors / hand shapes / link-next)
///     lives in its own rule class under <c>Rules/</c>, injected via DI.
///
///     A logger-only convenience constructor is retained so existing callers
///     (and tests) can instantiate the service with the default rule set.
/// </summary>
public sealed class ArrangementValidationService : IArrangementValidationService
{
    private readonly IAppLogger _logger;
    private readonly IArrangementRule[] _rules;
    private readonly IConfigurationService? _config;

    /// <summary>
    ///     DI-friendly constructor. Register each rule against
    ///     <see cref="IArrangementRule"/>; execution order is the order they
    ///     are resolved (i.e. registration order). With <paramref name="config" />
    ///     the lyric warnings follow <see cref="AppConfig.CheckLyrics" />; without it
    ///     they are always reported.
    /// </summary>
    public ArrangementValidationService(IAppLogger logger, IEnumerable<IArrangementRule> rules,
        IConfigurationService? config = null)
    {
        _logger = logger;
        _rules = rules.ToArray();
        _config = config;
    }

    /// <summary>The project's lyric findings. While Check lyrics is off the warnings are left
    /// out, read from the config on every call so a Settings change applies at the next check.</summary>
    public IReadOnlyList<ArrangementIssue> ValidateLyrics(ChartProject? project, IList<BeatMarker> beats)
    {
        var issues = LyricStyleRule.CheckAll(project, beats);
        if (_config == null || _config.LoadAppConfig().CheckLyrics) return issues;
        return [.. issues.Where(issue => issue.Severity != ArrangementIssueSeverity.Warning)];
    }

    /// <summary>
    ///     Convenience constructor that wires up the built-in rule set in the
    ///     same order the old partial-class implementation ran checks in.
    /// </summary>
    public ArrangementValidationService(IAppLogger logger)
        : this(logger, DefaultRules())
    {
    }

    public static IReadOnlyList<IArrangementRule> DefaultRules(IConfigurationService? config = null) => new IArrangementRule[]
    {
        new PhraseRule(),
        new NoteRule(),
        new ChordRule(),
        new SongEndAudioRule(),
        config == null ? new AnchorRule() : new AnchorRule(config),
        new HandShapeRule(),
        new IndexFingerAnchorRule(),
        new GripPlayabilityRule(),
        new HandShapeContentRule(),
        new ChordOutsideHandShapeRule(),
        config == null ? new PhraseAnchorRule() : new PhraseAnchorRule(config),
        new OpenNoteBendRule(),
        new LinkNextRule(),
        // Cross-engine ports (Log Charter + Editor on Fire parity):
        new CapoAnchorRangeRule(),
        new SlideTechniqueRule(),
        new TemplateAndOverlapRule(),
        // DotCharter-native pre-export gates (D-series), live in the FEHLER inspector:
        new ToneSilenceAndPhraseRule(),
        new ShowlightRule(),
        new DifficultyLevelRule(),
        config == null ? new HandShapeGapRule() : new HandShapeGapRule(config),
        new SectionNameVarietyRule(),
        new BoundaryCrossingRule(),
        new ToneConventionRule(),
        new CustomTuningRule(),
        new UnnamedTemplateCopyRule(),
        new ChordNameLengthRule(),
        new BassAgainstChordRule(),
        new NoteOutsideKeyRule(),
        new NearRepeatRule(),
        new FretHandPositionRule(),
        new SlideHandShiftRule(),
        new FingerRunRule(),
        new FhpChangeRule(),
        new HeldGripWithoutHandShapeRule(),
        new HandShiftTimingRule(),
        new OffGridRule(),
        new LeadInRule(),
        new TechniqueCombinationRule(),
        // No estimate store is shared here, so the audio comparisons stay silent on this path.
        new TempoMapRule(new AudioTempoEstimateStore()),
        new PhraseStructureRule(),
        config == null ? new SustainSpacingRule() : new SustainSpacingRule(config),
        new AudioCheckRule(),
        config == null ? new ChartingRulesRule() : new ChartingRulesRule(config),
    };

    /// <summary><paramref name="project" /> lets rules see PROJECT-level facts the
    /// arrangement cannot carry — the authored tone bodies. Optional, and null
    /// means unknown rather than empty: a caller that omits it gets no
    /// project-level findings rather than a screenful of false ones.</summary>
    public IReadOnlyList<ArrangementIssue> Validate(
        Arrangement? arrangement,
        IList<BeatMarker> beats,
        double? totalAudioLengthMs = null,
        ChartProject? project = null)
    {
        if (arrangement == null) return Array.Empty<ArrangementIssue>();

        // No beat grid ⇒ nothing can be judged: every rule positions its finding
        // on the beat map. Say so instead of returning an empty list — "I could
        // not check" and "I found nothing" are different answers, and only one of
        // them means the chart is fine. ChartExportValidator already calls this
        // state a hard error, so swallowing it here put the inspector in open
        // disagreement with the export dialog.
        if (beats.Count == 0)
        {
            return new[]
            {
                ArrangementIssues.Make(ArrangementIssueType.NoBeatGridSoNoChecksRan,
                    "Validation_NoBeatGridSoNoChecksRan")
            };
        }

        // A raw TotalAudioLengthMs of 0 means "no audio decoded", NOT "the
        // song ends at 0:00" — passing it through as a boundary made the
        // per-sound I29 checks flag EVERY sound of an audio-less chart
        // (1,011 duplicates on one GP import). Normalized here, at the ONE
        // boundary, so the rules never have to re-learn the convention;
        // SongEndAudioRule then reports the unchecked state once.
        if (totalAudioLengthMs is <= 0) totalAudioLengthMs = null;

        var context = ArrangementValidationContext.Build(arrangement, beats, totalAudioLengthMs, project);
        var issues = new List<ArrangementIssue>();

        var switches = _config?.LoadAppConfig().ChartingRules;
        var keyCheckOn = switches?.NoteOutsideKey == true;
        var nearRepeatOn = switches?.NearRepeatBar == true;
        foreach (var rule in _rules)
        {
            // D133 and D134 are charting rules, off until the charter switches them on: nothing is judged while off.
            if (rule is NoteOutsideKeyRule && !keyCheckOn) continue;
            if (rule is NearRepeatRule && !nearRepeatOn) continue;
            try
            {
                rule.Validate(context, issues);
            }
            catch (Exception ex)
            {
                var ruleName = rule.GetType().Name;
                _logger.Error(AppLogCategory.Editing,
                    $"Rule '{ruleName}' crashed validating '{arrangement.Name}'", ex);

                // A crashed rule checked NOTHING, and a shorter list with no
                // marker reads exactly like a cleaner chart. Surface it.
                issues.Add(ArrangementIssues.Make(ArrangementIssueType.ValidationRuleCrashed,
                    "Validation_ValidationRuleCrashed", args: [ruleName, ex.GetType().Name]));
            }
        }

        // D129 comes from the same rule as D128, which stays on: drop only the hint while its switch is off.
        if (switches?.FhpOneNoteMicroshift != true) issues.RemoveAll(i => i.Type == ArrangementIssueType.FhpOneNoteMicroshift);

        // An issue names a chart anchor, never an implied phrase-start copy: the fixers look it up in the level
        // and a copy is new on every pass, so the same finding would differ between two passes.
        for (var i = 0; i < issues.Count; i++)
        {
            if (issues[i].Anchor is { } anchor && context.ChartAnchorOf(anchor) is { } real && !ReferenceEquals(real, anchor))
                issues[i] = issues[i] with { Anchor = real };
        }

        // Stable order: non-positional first (TimeMs == null), then ascending
        // time, and — for everything those two leave equal — the order the rules
        // produced them in.
        //
        // That last clause is the whole point. A plain
        // `issues.Sort(comparer)` would be wrong: List<T>.Sort is INTROSORT: unstable, so
        // every pair the comparer calls equal (all findings sharing a time, and
        // all non-positional findings) would come out in an order nobody chose. Under
        // 17 elements introsort falls through to insertion sort and LOOKS
        // stable, which is why small charts never show it.
        //
        // The FEHLER tab is where it bit: IssueGrouping.Build buckets by
        // severity and documents that it "preserves the original issue order
        // inside each group", so a charter triaging a stack of findings on one
        // beat had the rows reshuffle under the cursor whenever an edit ANYWHERE
        // else added or removed a finding — a different list length makes
        // introsort pick different pivots and move unrelated rows.
        //
        // Carrying the production ordinal makes the comparator a TOTAL order, so
        // the result is a function of the findings alone.
        var ordered = new (ArrangementIssue Issue, int Ordinal)[issues.Count];
        for (var i = 0; i < issues.Count; i++) ordered[i] = (issues[i], i);

        Array.Sort(ordered, static (a, b) =>
        {
            if (a.Issue.HasTime != b.Issue.HasTime) return a.Issue.HasTime ? 1 : -1;
            if (a.Issue.HasTime)
            {
                var byTime = a.Issue.TimeMs!.Value.CompareTo(b.Issue.TimeMs!.Value);
                if (byTime != 0) return byTime;
            }

            return a.Ordinal.CompareTo(b.Ordinal);
        });

        var result = new List<ArrangementIssue>(ordered.Length);
        foreach (var entry in ordered) result.Add(entry.Issue);
        return result;
    }
}
