using DotCharter.Mcp.Tools;
using static DotCharter.Mcp.McpToolEntry;

namespace DotCharter.Mcp.ToolGroups;

/// <summary>What changes the app but not the chart: the Rocksmith export, the Mixer tab's settings, the file exports, stem separation, tone clips and a tone measured in the game.</summary>
internal static class McpAppActionGroup
{
    public static IEnumerable<McpToolEntry> Entries(McpToolContext c)
    {
        var (ui, chart, proposals, propose) = (c.Ui, c.Chart, c.Proposals, c.Propose);
        var export = new McpExportTool(ui, chart, c.Deps.Exporter);
        var mix = new McpMixerTools(ui, chart, c.Deps.Mixer);
        var files = new McpFileExportTools(ui, chart, c.Proposals.Operations.Naming, dcSong: c.Deps.DcSong);
        return
        [
            Write<NoArgs>("export_rocksmith", "Build the open project's Rocksmith package with the build the Rocksmith export dialog runs and return its warnings. Also refused when the export has blocking errors (see get_findings) or the package on disk was edited by the charter. It can take a while.",
                (_, _) => export.ExportAsync()),
            Write<SetSynthInstrumentArgs>("set_synth_instrument", "Set the chart synth's guitar or bass instrument (family): model, pickup, coil split, as the Mixer tab's instrument card does; saved with the player profile, or with the playing song tone when that tone has its own instrument. Refused while the model list has not loaded, or for a model, pickup or coil split the pickers do not offer.",
                (a, _) => mix.InstrumentAsync(a)),
            Write<SetSoundRoutingArgs>("set_sound_routing", "Set the Mixer tab's Instrument routing: source (songTones, ownRig, myInstrument, instrumentThroughRig) and seatRoute (guitarOnly, bassOnly, guitarAndBass). Refused with the card's reason when the setup cannot honour it (no VST instrument loaded, the plugin sandbox, one live input).",
                (a, _) => mix.RoutingAsync(a)),
            Write<SetEqArgs>("set_eq", "Set the Mixer tab's parametric EQ: enabled, preset (a key from get_mixer), route, trimDb, and for one band (1 to 6) bandEnabled, type, frequencyHz, gainDb and q. Refused for a value outside the module's ranges or while the audio engine has no EQ.",
                (a, _) => mix.EqAsync(a)),
            Write<SetStemArgs>("set_stem", "Set one stem strip of the Mixer tab (a name from get_mixer; original is the song's own mix): levelDb, muted, solo, with the strips' own rules (unmuting a stem mutes the original mix). The project keeps the levels and mutes, but as the faders do it marks the project changed without an undo step.",
                (a, _) => mix.StemAsync(a)),
            Write<ExportLevelArgs>("export_guitar_pro", "Write one arrangement level (the shown one when level is left out) as a Guitar Pro .gp file, as File > Export > Guitar Pro does. Also refused when a sound sits on a string the tuning lacks.",
                (a, _) => files.GuitarProAsync(a)),
            Write<NoArgs>("export_eof", "Write the whole project as an Editor on Fire .eof project, as File > Export > Editor on Fire does; also returns what the format could not carry.",
                (_, _) => files.EofAsync()),
            Write<ExportDcSongArgs>("export_dcsong", "Write the song as a DotCharter song package (.dcsong), as File > Export > DotCharter song does: the chart, the song audio as Opus (lossless true for FLAC), and the song's separated stems unless stems is false; also returns its size and any warnings. Also refused when the song has no audio or ffmpeg is missing.",
                (a, _) => files.DcSongAsync(a)),
            Write<SeparateStemsArgs>("separate_stems", "Propose separating the song's stems, as Tools > Separate Stems does, quoting the project revision from get_project. Refused when any stem archive already exists for the song (stale or unreadable too), when the song has no audio or its stems folder holds files: stems are never made again, replaced or deleted over MCP. Nothing runs while the proposal waits; it runs when the charter applies it in the app and cannot be undone.",
                (a, source) => propose.SeparateStemsAsync(source, a)),
            Write<ExportLevelArgs>("export_sheet_pdf", "Write one arrangement level as printable sheet music (PDF), as File > Export > Sheet music PDF does; staves 0 = notation, 1 = tab, 2 = both (default), letter true for US Letter instead of A4. Also refused like export_guitar_pro.",
                (a, _) => files.SheetPdfAsync(a)),
            Write<RenderToneClipArgs>("render_tone_clip", $"Hear a tone before and after an edit: a clip (default {McpToneClipTool.DefaultSeconds} s, at most {McpToneClipTool.MaxSeconds}) through the tone named by key and through an edit of it (proposal: a held propose_tone_edit id, or edit: volumeDb and gear), as 16-bit WAV files, each with rmsDb, peakDb, centroidHz, five band levels and the difference proposed minus current. Input: di (fromMs from where) or the stock riff; or bars (arrangement, arrangementName, fromMeasure, toMeasure, level): the DI from those bars or, with no di, the chart's notes on the synth. Offline, into export/tone-clips.",
                (a, _) => new McpToneClipTool(ui, chart, proposals, c.Deps.OfflineRig).RenderAsync(a)),
            Write<MeasureGameToneArgs>("measure_game_tone", $"Hear a project tone (key) in the running game through the in-game preview's route and measure it: rmsDb, peakDb, centroidHz, five band levels and drive (0 clean to 1 driven). Input: the stock riff (seconds, default {McpGameToneTool.DefaultSeconds}, at most {McpGameToneTool.MaxSeconds}) or bars (arrangement, arrangementName, fromMeasure, toMeasure, level) as the chart's notes. saveClip writes the recording to export/tone-clips. compareRig also renders it through DotCharter's rig: level, EQ and drive differences, and which pedal or rack explains them. Pauses a live in-game preview and puts it back; waits out a game restart. Refused with the reason when the game is not running (see start_game_session) or did not confirm the tone loaded.",
                (a, _) => new McpGameToneTool(ui, chart, c.Deps.GameTone, c.Deps.OfflineRig).MeasureAsync(a)),
            Write<StartGameSessionArgs>("start_game_session", $"Start the in-game tone session as the Tone Designer's Preview in: Rocksmith does: attach to a running game or start it (the same launcher, build check and reasons; never starts DotCharter), then wait up to waitSeconds (default {McpGameSessionTool.DefaultWaitSeconds}, at most {McpGameSessionTool.MaxWaitSeconds}) until it is ready. Answers state, ready and reason; refused with the reason when it cannot start.",
                (a, _) => new McpGameSessionTool(c.Deps.GameSession).StartAsync(a)),
            Write<NoArgs>("end_game_session", "End the in-game tone session: a game DotCharter started is quit, one the user started is only let go. Answers state.",
                (_, _) => new McpGameSessionTool(c.Deps.GameSession).EndAsync())
        ];
    }
}
