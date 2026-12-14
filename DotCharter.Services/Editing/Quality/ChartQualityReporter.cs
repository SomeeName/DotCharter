using DotCharter.Services.Export.Validation;

namespace DotCharter.Services.Editing.Quality;

/// <summary>
/// One verdict over every existing check (the model behind the "Ready to ship?"
///     report). It RUNS the checks and normalises what they say; it holds no rule of its own:
///     <list type="bullet">
///         <item>the arrangement rules, over every arrangement and level;</item>
///         <item>the export gate, <see cref="ChartExportValidator" />;</item>
///         <item>the difficulty estimate, per arrangement (a summary, not a finding);</item>
///     </list>
///     <para>Two checks sometimes report the SAME fault (a fret above 24 is both a rule and an
///     export error). <see cref="SameFault" /> names those pairs, and a pair at the same time in the
///     same arrangement is ONE finding carrying both records: the rule's element for jump-to and
///     the export's Fix.</para>
///     <para>The project is read as given: a caller that validates for export assembles it first
///     (<c>IProjectDocumentService.AssembleProject</c>), as the export readiness check does.</para>
/// </summary>
public sealed class ChartQualityReporter(IArrangementValidationService rules)
{
    /// <summary>Export keys whose fault a rule also reports, and that rule.</summary>
    internal static readonly IReadOnlyDictionary<string, ArrangementIssueType> SameFault =
        new Dictionary<string, ArrangementIssueType>(StringComparer.Ordinal)
        {
            [ChartExportValidator.KeyFretOutOfRange] = ArrangementIssueType.FretNumberMoreThan24,
            [ChartExportValidator.KeyNoteBelowCapo] = ArrangementIssueType.NoteFretBelowCapo,
            [ChartExportValidator.KeyOverlappingNotes] = ArrangementIssueType.OverlappingNotes,
            [ChartExportValidator.KeyTooManyPhrases] = ArrangementIssueType.MoreThan100Phrases,
            [ChartExportValidator.KeyFirstNoteTooEarly] = ArrangementIssueType.FirstNoteTooEarly,
            [ChartExportValidator.KeyEmptyPhrase] = ArrangementIssueType.EmptyPhrase,
            [ChartExportValidator.KeyToneNotDefined] = ArrangementIssueType.ToneChangeWithoutDefinition,
            [ChartExportValidator.KeyToneWithoutSlot] = ArrangementIssueType.ToneChangeWithoutMatchingTone
        };

    /// <summary>How far apart two checks may place the same fault and still be one finding.</summary>
    private const double SameTimeMs = 1.0;

    // The song audio's length a caller bound with WithAudioLength, used when Build is given none.
    private double? _audioLengthMs;

    /// <summary>
    ///     This reporter's checks with the song audio's length bound in, for callers that hand the reporter on (a proposal
    ///     step looks its finding up in the report later). Without it the after-song-end check cannot run and D05 says so.
    /// </summary>
    /// <summary>The arrangement rules this reporter runs, for a caller that fixes what they find (Fix chart's finding pass).</summary>
    public IArrangementValidationService Rules => rules;

    public ChartQualityReporter WithAudioLength(double audioLengthMs) => new(rules) { _audioLengthMs = audioLengthMs };

    public ChartQualityReport Build(ChartProject project, double? audioLengthMs = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        audioLengthMs ??= _audioLengthMs;
        var findings = new List<QualityFinding>();
        var exportFindings = new ChartExportValidator().Validate(project);
        var merged = new bool[exportFindings.Count];

        foreach (var arrangement in project.Arrangements)
        {
            Dictionary<object, ChartLevel>? levels = null;
            var uniqueName = Named(project, arrangement.Name) == arrangement;
            foreach (var issue in rules.Validate(arrangement, project.Beats, audioLengthMs, project))
            {
                var element = (object?)issue.Note ?? (object?)issue.Chord ?? (object?)issue.HandShape ?? issue.Anchor;
                ChartLevel? level = null;
                if (element != null)
                {
                    levels ??= LevelsByElement(arrangement);
                    level = levels.GetValueOrDefault(element);
                }

                var exportIndex = uniqueName ? SameFaultIndex(exportFindings, merged, arrangement.Name, issue) : -1;
                var export = exportIndex < 0 ? null : exportFindings[exportIndex];
                if (exportIndex >= 0) merged[exportIndex] = true;

                var severity = Severity(issue);
                if (export != null && Severity(export) > severity) severity = Severity(export);
                findings.Add(new QualityFinding(
                    export == null ? QualityChecks.ChartRules : QualityChecks.ChartRules | QualityChecks.ExportValidation,
                    severity, issue.Code, arrangement, level, issue.TimeMs ?? export?.TimeMs, element, issue, export));
            }
        }

        findings.AddRange(LyricFindings(project));

        for (var i = 0; i < exportFindings.Count; i++)
        {
            if (merged[i]) continue;
            var export = exportFindings[i];
            findings.Add(new QualityFinding(QualityChecks.ExportValidation, Severity(export), export.MessageKey,
                Named(project, export.ArrangementName), null, export.TimeMs, null, null, export));
        }

        var order = new Dictionary<Arrangement, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < project.Arrangements.Count; i++) order.TryAdd(project.Arrangements[i], i);
        var sorted = findings
            .OrderBy(f => f.Arrangement == null ? -1 : order.GetValueOrDefault(f.Arrangement, int.MaxValue))
            .ThenBy(f => f.TimeMs ?? double.MinValue)
            .ThenByDescending(f => f.Severity)
            .ToList();

        var summaries = project.Arrangements.Select(a =>
        {
            var own = sorted.Where(f => ReferenceEquals(f.Arrangement, a)).ToList();
            return new ArrangementQuality(a, ChartDifficultyEstimator.Estimate(a, project.Beats),
                own.Count(f => f.Severity == QualitySeverity.Error),
                own.Count(f => f.Severity == QualitySeverity.Important),
                own.Count(f => f.Severity == QualitySeverity.Warning));
        }).ToList();

        return new ChartQualityReport(sorted, summaries);
    }

    /// <summary>Lyrics belong to the project, so their style findings are listed once, under no arrangement.
    /// They come through the rules service, which leaves the warnings out while Check lyrics is off.</summary>
    private IEnumerable<QualityFinding> LyricFindings(ChartProject project) =>
        rules.ValidateLyrics(project, project.Beats).Select(issue => new QualityFinding(QualityChecks.ChartRules,
            Severity(issue), issue.Code, null, null, issue.TimeMs, null, issue, null));

    private static int SameFaultIndex(IReadOnlyList<ExportValidationFinding> exports, bool[] merged, string arrangementName,
        ArrangementIssue issue)
    {
        for (var i = 0; i < exports.Count; i++)
        {
            var export = exports[i];
            if (merged[i] || export.ArrangementName != arrangementName) continue;
            if (!SameFault.TryGetValue(export.MessageKey, out var type) || type != issue.Type) continue;
            var sameTime = issue.TimeMs is { } a
                ? export.TimeMs is { } b && Math.Abs(a - b) <= SameTimeMs
                : export.TimeMs == null;
            if (sameTime) return i;
        }

        return -1;
    }

    private static QualitySeverity Severity(ArrangementIssue issue) =>
        issue.Severity == ArrangementIssueSeverity.Important ? QualitySeverity.Important : QualitySeverity.Warning;

    private static QualitySeverity Severity(ExportValidationFinding finding) =>
        finding.Severity == ExportFindingSeverity.Error ? QualitySeverity.Error : QualitySeverity.Warning;

    /// <summary>The ONE arrangement carrying <paramref name="name" />, or null when none or several
    /// do — the rule <c>RocksmithFixes.ArrangementNamed</c> applies to an export finding's name.</summary>
    private static Arrangement? Named(ChartProject project, string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        Arrangement? found = null;
        foreach (var arrangement in project.Arrangements)
        {
            if (arrangement.Name != name) continue;
            if (found != null) return null;
            found = arrangement;
        }

        return found;
    }

    private static Dictionary<object, ChartLevel> LevelsByElement(Arrangement arrangement)
    {
        var map = new Dictionary<object, ChartLevel>(ReferenceEqualityComparer.Instance);
        foreach (var level in arrangement.Levels)
        {
            foreach (var note in level.Notes) map.TryAdd(note, level);
            foreach (var chord in level.Chords) map.TryAdd(chord, level);
            foreach (var shape in level.HandShapes) map.TryAdd(shape, level);
            foreach (var anchor in level.Anchors) map.TryAdd(anchor, level);
        }

        return map;
    }
}
