using DotCharter.Core.Domain.Validation;
using DotCharter.Services.Infrastructure.Configuration;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     get_charting_rules: the charter's own rules from Settings ▸ Charting rules (<see cref="ChartingRulesConfig" />),
///     app settings that no project stores. Each checked rule names whether it is on, what it asks in the app's own
///     English words, and the finding code the chart checker gives where a chart breaks it; the notes are the charter's
///     other rules as plain text. Without the app's config every rule reads as off and the notes as empty. Every rule is
///     off until the charter switches it on, so the answer (and <c>ping</c>) also lists the rules that are off by id: the
///     checker raises no finding for those and refuses no proposal that breaks them.
/// </summary>
internal static class McpChartingRules
{
    private static readonly McpEnglishText Text = new();

    /// <summary>What the answers say when some rules are off.</summary>
    public const string OffNote = "The rules listed in off are switched off in Settings > Charting rules: the chart checker raises no " +
        "finding for them and refuses no proposal that breaks them.";

    public static object Read(Func<AppConfig>? config)
    {
        var rules = Rules(config);
        var off = Off(rules);
        return new
        {
            rules = new object[]
            {
                Row("phraseHasSection", rules.PhraseHasSection, "PhraseHasSection", ArrangementIssueType.RulePhraseWithoutSection),
                Row("emptySectionIsNoguitar", rules.EmptySectionIsNoguitar, "EmptySectionIsNoguitar", ArrangementIssueType.RuleEmptySectionNotNoguitar),
                Row("fhpShiftOnNote", rules.FhpShiftOnNote, "FhpShiftOnNote", ArrangementIssueType.RuleFhpShiftOffNote),
                Row("noOneFretFhpShift", rules.NoOneFretFhpShift, "NoOneFretFhpShift", ArrangementIssueType.RuleOneFretFhpShift),
                Row("noteOutsideKey", rules.NoteOutsideKey, "NoteOutsideKey", ArrangementIssueType.NoteOutsideKey),
                Row("nearRepeatBar", rules.NearRepeatBar, "NearRepeatBar", ArrangementIssueType.NearRepeatBar),
                Row("fhpOneNoteMicroshift", rules.FhpOneNoteMicroshift, "FhpOneNoteMicroshift", ArrangementIssueType.FhpOneNoteMicroshift),
                new
                {
                    id = "maxToneEffects",
                    on = rules.LimitToneEffects,
                    limit = rules.EffectLimit,
                    rule = Text["Settings_Rule_LimitToneEffects"],
                    detail = Text["Settings_Tip_Rule_LimitToneEffects"],
                    finding = ArrangementIssueType.RuleTooManyToneEffects.GetCode()
                }
            },
            notes = rules.Notes ?? "",
            off,
            offNote = off.Count > 0 ? OffNote : null
        };
    }

    /// <summary>The ids of the checked rules that are switched off, in the order <see cref="Read" /> lists them.</summary>
    public static List<string> Off(Func<AppConfig>? config) => Off(Rules(config));

    private static List<string> Off(ChartingRulesConfig rules) =>
    [
        .. new (string Id, bool On)[]
            {
                ("phraseHasSection", rules.PhraseHasSection), ("emptySectionIsNoguitar", rules.EmptySectionIsNoguitar),
                ("fhpShiftOnNote", rules.FhpShiftOnNote), ("noOneFretFhpShift", rules.NoOneFretFhpShift), ("noteOutsideKey", rules.NoteOutsideKey), ("nearRepeatBar", rules.NearRepeatBar), ("fhpOneNoteMicroshift", rules.FhpOneNoteMicroshift),
                ("maxToneEffects", rules.LimitToneEffects)
            }
            .Where(r => !r.On).Select(r => r.Id)
    ];

    private static ChartingRulesConfig Rules(Func<AppConfig>? config) => config?.Invoke().ChartingRules ?? new ChartingRulesConfig();

    private static object Row(string id, bool on, string key, ArrangementIssueType finding) => new
    {
        id,
        on,
        rule = Text["Settings_Rule_" + key],
        detail = Text["Settings_Tip_Rule_" + key],
        finding = finding.GetCode()
    };
}
