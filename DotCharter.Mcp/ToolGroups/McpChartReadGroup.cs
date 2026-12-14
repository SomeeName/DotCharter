using DotCharter.Mcp.Tools;
using static DotCharter.Mcp.McpToolEntry;

namespace DotCharter.Mcp.ToolGroups;

/// <summary>The chart reads: the project, the beat grid, the structure, the markers, the sounds, the chord templates, the anchors and the hand shapes.</summary>
internal static class McpChartReadGroup
{
    public static IEnumerable<McpToolEntry> Entries(McpToolContext c)
    {
        var (ui, chart) = (c.Ui, c.Chart);
        return
        [
            Read<NoArgs>("get_project", "The open chart: title, artist, length, the project revision (propose_steps quotes it), the audio length, the leading silence already added, where measure 1 starts, the first note, whether the beat map is locked, and its arrangements (index, name, type, subtype, strings, tuning, tuning offsets per string, capo, cent offset, levels, revision).",
                (_, _) => ui.InvokeAsync(() => c.KeepRevision(McpChartReader.Project(chart)))),
            Read<BeatsArgs>("get_beats", "The beat grid of a measure range: start time, time signature, tempo, beat times, each beat's tempo and the anchor beats (1-based) per measure. The beat steps of propose_steps name a beat by measure and beat as listed here.",
                (a, _) => ui.InvokeAsync(() => McpChartReader.Beats(chart, a))),
            Read<StructureArgs>("get_structure", "Sections and phrases: name, start, end and iteration. compact: true gives one short row per marker: at, k (s section, p phrase), name, i (iteration); the end is the next marker's start. For a whole song.",
                (a, _) => ui.InvokeAsync(() => McpChartReader.Structure(chart, a))),
            Read<EventsArgs>("get_events", "Markers in a range (measures or ms): position, section, phrase and the event codes (B0, B1, e0, e1, e2, E3, D3, E13: ticks and crowd cues) each carries. Quote positions back to the event steps of propose_steps.",
                (a, _) => ui.InvokeAsync(() => McpChartReader.Events(chart, a))),
            Read<RangeArgs>("get_sounds", $"Notes and chords in a range on one level (at most {McpPaging.MaxSounds} per page): string, fret, sustain, techniques; a chord's template, frets, fingers and name.",
                (a, _) => ui.InvokeAsync(() => McpChartReader.Sounds(chart, a))),
            Read<NotesArgs>("get_notes", $"Notes and chords in a range on one level with every field (at most {McpPaging.MaxSounds} per page): string, fret, the sustain's end (endAt and ms), techniques, slide targets, bend points, finger and pick direction; a chord's template, flags and each of its notes. Read it before a notes step in propose_steps. compact: true gives each row as only at, s, f (or c and n [string, fret] pairs), each with t, only the fields set (techniques: false drops t); several times smaller, for a whole song.",
                (a, _) => ui.InvokeAsync(() => McpNoteReader.Notes(chart, a))),
            Read<TemplateArgs>("get_chord_templates", "Chord templates (with a range: those used there): id, frets, fingers, name, display name, arpeggio flag, how many chords and hand shapes use each, and where the hand shapes holding it start.",
                (a, _) => ui.InvokeAsync(() => McpChartReader.ChordTemplates(chart, a))),
            Read<AnchorArgs>("get_anchors", "FHP (fret hand position) anchors in a range: position, fret and width. compact: true gives at, f and w, w only where the width differs from the anchor before (the level's first always has it).", (a, _) => ui.InvokeAsync(() => McpChartReader.Anchors(chart, a))),
            Read<RangeArgs>("get_hand_shapes", "Hand shapes in a range: span, template id, arpeggio flag and the chord template they hold (frets, fingers, name). Quote a hand shape's start back to the hand-shape steps of propose_steps.",
                (a, _) => ui.InvokeAsync(() => McpChartReader.HandShapes(chart, a)))
        ];
    }
}
