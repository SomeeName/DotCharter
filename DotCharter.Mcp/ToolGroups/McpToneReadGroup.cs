using DotCharter.Mcp.Tools;
using static DotCharter.Mcp.McpToolEntry;

namespace DotCharter.Mcp.ToolGroups;

/// <summary>The tone reads: the project's tones (or another file's), one tone in full, a tone's measured sound summary, the song's tone levels, the gear catalogue, an arrangement's tone slots and tone changes.</summary>
internal static class McpToneReadGroup
{
    public static IEnumerable<McpToolEntry> Entries(McpToolContext c)
    {
        var (ui, chart) = (c.Ui, c.Chart);
        return
        [
            Read<TonesArgs>("get_tones", "The project's Rocksmith tones: key, name, revision, volume, descriptors, amp and how many places use each; also keys the chart uses with no tone behind them (rename one with propose_tone_rename, revision 0). With project (a .dcproj, .rscp or .dcsong path, relative to the project folder or full), the tones saved in that file instead, read-only.",
                (a, _) => a.Project is null ? ui.InvokeAsync(() => McpToneReader.Tones(chart, a)) : McpToneReader.OtherTonesAsync(chart, ui, a)),
            Read<SearchTonesArgs>("search_tones", "Search the tones of the user's other projects (the recent projects, never the open one) by name (query: a text in the tone's name, key or song) and by character (clean, chorus, overdrive, lead, bass: matched on the tone's descriptors, name and gear). Each tone comes with its chain, descriptors, the song and the arrangements using it; projects that cannot be read are listed in skipped. Read-only; copy one with propose_tone_import.",
                (a, _) => McpToneReader.SearchOthersAsync(chart, ui, c.Deps.Config, a)),
            Read<ToneArgs>("get_tone", "One tone in full: volume, descriptors, the gear and knob values per slot, and where the chart uses it. With project, that tone from another project or song package, read-only, to copy with propose_tone.",
                (a, _) => a.Project is null ? ui.InvokeAsync(() => McpToneReader.Tone(chart, a)) : McpToneReader.OtherToneAsync(chart, ui, a)),
            Read<ToneSummaryArgs>("get_tone_summary", "What a tone sounds like, measured offline through its whole chain: an EQ curve (40 Hz to 16 kHz), total gain, which units add the drive, and its modulation and echo (type, depth, mix).",
                (a, _) => new McpToneSoundTools(ui, chart, c.Deps.OfflineRig).SummaryAsync(a)),
            Read<ToneLevelsArgs>("get_tone_levels", "How loud the song's tones play on a fixed test clip (LUFS, peak, true peak), the spread between them, and the Volume per tone that levels them, with the propose_tone_edit arguments that apply it. keys: some tones only.",
                (a, _) => new McpToneSoundTools(ui, chart, c.Deps.OfflineRig).LevelsAsync(a)),
            Read<GearCatalogArgs>("get_gear_catalog", "The gear a tone may use, by type: key, name, category, and each knob's key, unit, range and default. The first page also lists the slots, the volume range and the descriptors.",
                (a, _) => ui.InvokeAsync(() => McpToneReader.GearCatalog(chart, a))),
            Read<ToneExportArgs>("get_tone_export_preview", "What each project tone (or the one key) becomes in Rocksmith, read the way the game reads it, nothing written: per gear slot the game gear it maps to or why it has none (unmapped), knobs clipped (with gameValue and range) or dropped, and volumeDb with the gameVolumeDb the game uses.",
                (a, _) => ui.InvokeAsync(() => McpToneExportPreviewTool.Read(chart, a))),
            Read<StructureArgs>("get_tone_slots", "Which tones an arrangement uses: its base, slots A to D, and its tone changes.",
                (a, _) => ui.InvokeAsync(() => McpToneReader.Slots(chart, a))),
            Read<StructureArgs>("get_tone_changes", "Each tone change of an arrangement in time order: index (what the tone-change steps of propose_steps name), position, time in ms, tone key, and whether the arrangement declares the tone and the project defines it.",
                (a, _) => ui.InvokeAsync(() => McpToneReader.Changes(chart, a)))
        ];
    }
}
