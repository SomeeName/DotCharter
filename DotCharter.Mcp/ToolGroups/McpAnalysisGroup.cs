using DotCharter.Mcp.Tools;
using DotCharter.Services.Infrastructure.Configuration;
using static DotCharter.Mcp.McpToolEntry;

namespace DotCharter.Mcp.ToolGroups;

/// <summary>Analysis across arrangements: the overview, the song form, the imported tab, the comparisons, the diff, the linked measures and the sync preview.</summary>
internal static class McpAnalysisGroup
{
    public static IEnumerable<McpToolEntry> Entries(McpToolContext c)
    {
        var (ui, chart) = (c.Ui, c.Chart);
        var analysis = new McpAnalysisTools(c.Deps.Reporter, ui, chart);
        var links = new McpLinkTools(ui, chart, c.Deps.LinkRule);
        var songForm = new McpSongFormTool(ui, chart);
        var tab = new McpTabTool(ui, chart, c.Proposals.Operations.Naming);
        var tabDiff = new McpTabDiffTool(ui, chart, c.Deps.Config ?? (() => new AppConfig()), c.Proposals.Operations.Naming);
        return
        [
            Read<OverviewArgs>("arrangement_overview", "One row per arrangement (all but vocals when none are named): difficulty, levels, notes and chords of the hardest level, played measures, measures that repeat inside it, measures it plays the same as each compatible arrangement at the same place, linked measures and share, and its finding counts.",
                (a, _) => analysis.OverviewAsync(a)),
            Read<SongFormArgs>("get_song_form", "The song's form, to find its sections: per measure (fromMeasure to toMeasure, all when left out) its start, a pattern number (measures with the same number play the same in every picked arrangement, 0 = nothing played) and each stem's loudness in dB; the passages that repeat (fromMeasure to toMeasure sound like sameAsFrom to sameAsTo); and suggested section starts where a stem's loudness jumps or a long repeat starts or ends. Loudness comes only from stems already on disk; with none, noStems says so. Stems are never separated for it. audio: true adds vocals, guitar and onsets per measure.",
                (a, _) => songForm.ReadAsync(a)),
            Read<TabArgs>("get_tab", $"The imported Guitar Pro tab (or the .gp at path) per chart measure, at most {McpTabTool.MaxMeasures}: written bar, marker, meter, tempos (linear = ramp), sync point, tones, notes (gpSlide = the tab's slide flags); audio: padding, matchesSongAudio; unavailable says why.",
                (a, _) => tab.ReadAsync(a)),
            Read<TabDiffArgs>("diff_tab", $"A Guitar Pro track (the recorded tab, or the .gp at path; track = its id) against an arrangement's hardest level, at most {McpCompareTools.MaxRows} rows per page: category missing (tab only), added (arrangement only), otherPitch, otherStringFret, otherRhythm, otherChord, techniques (fields), with counts.",
                (a, _) => tabDiff.ReadAsync(a)),
            Read<CompareArgs>("compare_structure", "Sections and phrases across arrangements: only the places where they disagree, one name (or null) per arrangement in the order of arrangements, plus counts and how many places agree.",
                (a, _) => ui.InvokeAsync(() => McpCompareTools.Structure(chart, a))),
            Read<CompareArgs>("compare_tones", "Tone changes across arrangements: only the places where they disagree, one tone key (or null) per arrangement, plus each arrangement's base and slots A to D.",
                (a, _) => ui.InvokeAsync(() => McpCompareTools.Tones(chart, a))),
            Read<CompareArgs>("compare_chord_names", "Chord shapes (frets) used under more than one name, within and across arrangements with the same strings, tuning and capo: each name with the arrangements, template ids and use counts.",
                (a, _) => ui.InvokeAsync(() => McpCompareTools.ChordNames(chart, a))),
            Read<CompareArgs>("compare_arrangements", "Where arrangements differ, in time order: sections and phrases, FHP anchors on their hardest levels, and tone changes.",
                (a, _) => ui.InvokeAsync(() => McpCompareTools.Arrangements(chart, a))),
            Read<CompareArgs>("compare_fhp", "Measures that two compatible arrangements play the same on their hardest level but with a different FHP (fret hand position): the measure, the pair, where they first differ and the two values.",
                (a, _) => analysis.FhpAsync(a)),
            Read<DiffArgs>("diff_arrangements", $"What changes from one arrangement to another on their hardest levels (at most {McpCompareTools.MaxRows} rows per page): added, removed and changed notes, chords, anchors, hand shapes, mutes, sections, phrases and tone changes, counts per measure, and the header fields that differ.",
                (a, _) => analysis.DiffAsync(a)),
            Read<LinkGroupsArgs>("get_link_groups", $"The linked-measure groups (at most {McpLinkTools.MaxRows} per page): groupId, letter, name and each placement (arrangement index and name, first and last measure). Link steps in propose_steps quote groupId and group.",
                (a, _) => ui.InvokeAsync(() => links.Groups(a))),
            Read<LinkSuggestionsArgs>("find_link_suggestions", $"Measures that play the same within and across compatible arrangements (same strings, tuning and capo, never bass with guitar) and could be linked, as the editor's Link all finds them (at most {McpLinkTools.MaxRows} per page): name, measures, runs, join (an existing group the runs would join), and nearMatch with where it first differs (never linked).",
                (a, _) => links.SuggestionsAsync(a)),
            Read<LinkSuggestionsArgs>("find_near_repeats", $"Bars that play a riff except for one or two notes, per arrangement on its hardest level (all but vocals when none are named; at most {McpLinkTools.MaxRows} groups per page): riff (the bars that play it exactly), copies, and nearRepeats with each differing note (at, plays, riffPlays as string/fret, - for none). Onsets match within a 1/48 beat; sustains are not compared. The copyToNearRepeats step carries one bar to its near repeats.",
                (a, _) => links.NearRepeatsAsync(a)),
            Read<SyncArgs>("preview_sync", "What a copyEdits step from one arrangement onto another would carry over, changing nothing: shared sounds, changed ones, hand shapes, anchors, templates, pitch matching, skipped open strings. Optional features and fromMeasure, toMeasure preview the same selection a copyEdits step takes, echoed as selection; a refused pair comes back compatible false with code and reason.",
                (a, _) => ui.InvokeAsync(() => McpCompareTools.Sync(chart, a)))
        ];
    }
}
