using DotCharter.Mcp.Tools;
using static DotCharter.Mcp.McpToolEntry;

namespace DotCharter.Mcp.ToolGroups;

/// <summary>The checks before an edit: what a marker would cut, how playable a plan is, the findings, what each finding code means and the charter's own rules.</summary>
internal static class McpCheckGroup
{
    public static IEnumerable<McpToolEntry> Entries(McpToolContext c)
    {
        var (ui, chart, config) = (c.Ui, c.Chart, c.Deps.Config);
        return
        [
            Read<CrossingsArgs>("find_marker_crossings", $"Before placing phrase or section markers: for each candidate position (grid spelling, at most {McpCrossingsReader.MaxPositions}) the hand shapes, held notes, chord notes and link placements a marker there would cut through, and the phrases next to it that would hold no note or chord (emptyPhrases) or play with no FHP anchor before their first sound (phrasesWithoutAnchor, E06) once markers stand at every candidate and existing phrase (end null = the song's end).",
                (a, _) => ui.InvokeAsync(() => McpCrossingsReader.Crossings(chart, a))),
            Read<ScorePlayabilityArgs>("score_playability", "Score candidate anchor and fingering plans over a measure range, and the chart as it is (current), proposing nothing: shifts, stretch, grip conflicts (D114 to D117) and findings; lower score is easier. Bass arrangements are scored the bass way (one finger per fret, slap on the index, the same finger through a slide); bass: true or false picks the mode.",
                (a, _) => McpPlayabilityTool.ScoreAsync(ui, chart, a)),
            Read<SuggestAnchorsArgs>("suggest_anchors", "Dry run of the suggestAnchors step over measures fromMeasure to toMeasure (a phrase): the anchors there now beside the smallest set that covers every note under the charting rules (generator plus rule check), and the findings before and after. status none says why (a suggestion that would add a finding is refused).",
                (a, _) => McpAnchorSuggestTool.SuggestAsync(ui, chart, a)),
            Read<FingeringSummaryArgs>("get_fingering_summary", "Per phrase, the hardest first (limit, default 20): fret range, widest stretch (frets, where, overStretch past the generator's limit), hand shifts and the biggest one, and the busiest one or two measures. Bass arrangements are read the bass way; bass: true or false picks the mode.",
                (a, _) => McpFingeringSummaryTool.ReadAsync(ui, chart, a)),
            Read<LevelCountsArgs>("get_level_counts", "Per phrase, the notes and chords of every difficulty level and how many each level adds. A step is marked bigJump (adds over half of the top level's sounds) or addsNothing (adds none, a higher level still does). unevenOnly: true lists only phrases with a marked step.",
                (a, _) => McpLevelCountsTool.ReadAsync(ui, chart, a)),
            Read<FindingArgs>("get_findings", $"The quality report's findings for an arrangement (at most {McpPaging.MaxFindings} per page): code, severity, message, time (at as measure.beat, and ms; the finding steps take either), whether auto-fix can repair it, whether the charter ignored it, and fixes: whether the Issues tab offers a Fix (fixFinding, fixAll), its button text, a preview and the alternative, if any. summary: true gives counts per code and per song section (ignored apart) with a first spot each, not the list.",
                (a, _) => c.Findings.ReadAsync(a)),
            Read<NoArgs>("get_export_preview", $"What a Rocksmith export would drop, change or refuse, from a dry run of the export's own steps on a copy (nothing is written), the list the export dialog shows: per change its kind (refused, levelsGenerated, phraseRenamed, anchorCopiedToPhraseStart, techniqueChanged, noteMoved, ...), arrangement, ms and measure, string and fret, subject, before and after. At most {McpExportPreviewTool.MaxChanges}. Can take seconds.",
                (_, _) => McpExportPreviewTool.ReadAsync(ui, chart, config)),
            Read<NoArgs>("get_finding_codes", "What every chart finding code means (code, meaning, severity, rule), in the app's own words from the Issues tab; a rejected proposal's finding rows name these codes. Needs no open chart.",
                (_, _) => Task.FromResult(McpFindingCodes.List())),
            Read<NoArgs>("get_charting_rules",
                "The charter's own charting rules (app settings, the same for every chart): each checked rule, on or off, with the finding code it raises, and notes, plain-text rules to follow. Needs no open chart.",
                (_, _) => Task.FromResult(McpChartingRules.Read(config)))
        ];
    }
}
