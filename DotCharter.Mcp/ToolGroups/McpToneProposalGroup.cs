using DotCharter.Mcp.Tools;
using static DotCharter.Mcp.McpToolEntry;

namespace DotCharter.Mcp.ToolGroups;

/// <summary>The tone proposals: a new tone, an edit, a new key, a delete and an arrangement's tones.</summary>
internal static class McpToneProposalGroup
{
    public static IEnumerable<McpToolEntry> Entries(McpToolContext c)
    {
        var propose = c.Propose;
        return
        [
            Write<ProposeToneArgs>("propose_tone", "Propose a new tone: key, name, volume, one to three descriptors, and its gear by slot (Amp and Cabinet are required). Knobs you leave out are at their default.",
                (a, source) => propose.ToneAsync(source, a)),
            Write<ProposeToneImportArgs>("propose_tone_import", "Propose copying a tone of another project or song package into this project, as it is (key, name and gear): project is the file, key the tone's key there (find it with search_tones). A key this project already has is refused.",
                (a, source) => propose.ToneImportAsync(source, a)),
            Write<ProposeToneEditArgs>("propose_tone_edit", "Propose changes to a tone, quoting its revision. Send only what changes, down to one knob; everything else stays. Other gear in a slot starts at its default knobs.",
                (a, source) => propose.ToneEditAsync(source, a)),
            Write<ProposeToneRenameArgs>("propose_tone_rename", "Propose a new key for a tone, quoting its revision. Every place that uses the tone follows.",
                (a, source) => propose.ToneRenameAsync(source, a)),
            Write<ProposeToneDeleteArgs>("propose_tone_delete", "Delete an unused tone (key, revision), or all unused tones (removeUnused).",
                (a, source) => propose.ToneDeleteAsync(source, a)),
            Write<ProposeArrangementTonesArgs>("propose_arrangement_tones", "Propose which project tones an arrangement uses (tones: the full list of tone keys) and which one it starts on (default), quoting the arrangement's revision. A part you leave out stays. Export picks the Rocksmith slots: Base is the default, A to Z the other tones in order of first use. base: a held proposal's id to check on top of (apply it first).",
                (a, source) => propose.ArrangementTonesAsync(source, a))
        ];
    }
}
