using DotCharter.Mcp.Tools;
using static DotCharter.Mcp.McpToolEntry;

namespace DotCharter.Mcp.ToolGroups;

/// <summary>The project data beside the chart: song metadata, audio check spots, annotations, bookmarks, the riff library, lyrics and the mixer.</summary>
internal static class McpProjectReadGroup
{
    public static IEnumerable<McpToolEntry> Entries(McpToolContext c)
    {
        var (ui, chart, riffs) = (c.Ui, c.Chart, c.Deps.Riffs);
        var mix = new McpMixerTools(ui, chart, c.Deps.Mixer);
        return
        [
            Read<NoArgs>("get_song_metadata", "The song metadata the Song metadata dialog edits and the setSongMetadata step sets: title, artist, album, year, preview start (text and ms, empty = automatic), charter, genre, version, original-script artist and title, the sort names, the DLC key, how many show lights the project holds and the audio length.",
                (_, _) => ui.InvokeAsync(() => McpMetadataReader.Metadata(chart))),
            Read<NoArgs>("get_showlights", "The project's show lights in list order: index (what the moveShowlight and removeShowlight steps of propose_steps name), type, lane, colour, at and ms, and whether it sits after the last beat (D130); the audio end and last beat the D12 and D130 checks use; and the types addShowlight takes. generateShowlights with overwrite replaces the whole set.",
                (_, _) => ui.InvokeAsync(() => McpMetadataReader.Showlights(chart))),
            Read<StructureArgs>("get_audio_check_spots", "The audio check spots (finding D110) of an arrangement that still need a listen, in time order: index, position, time in ms and reason. The setAudioCheckSpots step of propose_steps marks the first or all of them checked.",
                (a, _) => ui.InvokeAsync(() => McpMetadataReader.AudioCheckSpots(chart, a))),
            Read<NoArgs>("get_annotations", "The project's annotations in list order: index (what the annotation steps of propose_steps name), time in ms, measure, kind (note, reminder or mark), text and whether it is resolved.",
                (_, _) => ui.InvokeAsync(() => McpMetadataReader.Annotations(chart))),
            Read<NoArgs>("get_bookmarks", "The project's bookmarks: slot (0 to 9), time in ms and measure. The setBookmark and clearBookmark steps of propose_steps change them.",
                (_, _) => ui.InvokeAsync(() => McpMetadataReader.Bookmarks(chart))),
            Read<NoArgs>("get_riffs", "The riff library, newest first: each riff's id (what the pasteRiff, renameRiff and deleteRiff steps of propose_steps name), name, note, chord, hand-shape and anchor counts, length in beats, and the arrangement it was captured from (type, strings, tuning, capo). The library is the charter's own, kept outside any chart; it reads no chart.",
                (_, _) => ui.InvokeAsync(() => McpRiffReader.Riffs(riffs))),
            Read<LyricsArgs>("get_lyrics", "The vocal tracks (vocalTrack index, vocalTrackName, colour, line and syllable counts) and the syllables of one track in time order (the named one, or the first): line, at and end (grid and ms), text, wordPart, lineEnd, pitch (null = spoken) and the auto-sync review marks. The lyric steps name a track by vocalTrack and vocalTrackName and a syllable by its at.",
                (a, _) => ui.InvokeAsync(() => McpLyricReader.Lyrics(chart, a))),
            Read<NoArgs>("get_mixer", "What the inspector's Mixer tab shows. playStyle is project state: how the chart synth plays the guitar and bass parts (the setSynthPlayStyle step changes it). mixer is app and session state: the synth instrument per family (model, pickup, coil split, what the pickers offer, the song tone that overrides it), the sound routing (source, seat route, why a choice is unavailable), the EQ (on, preset, route, trim, six bands) and the stem strips (level in dB, mute, solo); the set_ tools change those at once.",
                (_, _) => mix.ReadAsync())
        ];
    }
}
