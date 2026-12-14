using DotCharter.Mcp.Tools;
using static DotCharter.Mcp.McpToolEntry;

namespace DotCharter.Mcp.ToolGroups;

/// <summary>
///     The tempo reads the Tempo map menu runs (the beat-grid alignment, the BPM estimate and the fit to the recording) and
///     the reads of the audio itself.
/// </summary>
internal static class McpTempoReadGroup
{
    public static IEnumerable<McpToolEntry> Entries(McpToolContext c)
    {
        var tempo = c.Tempo;
        var features = new McpAudioFeaturesTool(c.Ui, c.LiveChart, c.Deps.TempoSources, c.Deps.AudioFeatures);
        var curve = new McpTempoCurveTool(c.Ui, c.Chart, c.LiveChart, c.Deps.TempoSources, c.Deps.AudioFeatures);
        var offsets = new McpAudioOffsetsTool(c.Ui, c.Chart, c.LiveChart, c.Deps.TempoSources, c.Deps.AudioFeatures);
        var stemNotes = new McpStemNoteCheckTool(c.Ui, c.Chart, c.Deps.StemPitchTracks);
        var stemProbe = new McpStemProbeTool(c.Ui, c.Chart, c.Deps.StemPitchTracks);
        var stemGaps = new McpStemGapTool(c.Ui, c.Chart, c.Deps.StemPitchTracks);
        var stemSustains = new McpStemSustainTool(c.Ui, c.Chart, c.Deps.StemPitchTracks);
        var stemMutes = new McpStemMuteTool(c.Ui, c.Chart, c.Deps.StemPitchTracks);
        var stemTechniques = new McpStemTechniqueTool(c.Ui, c.Chart, c.Deps.StemPitchTracks);
        var stemRhythm = new McpStemRhythmTool(c.Ui, c.Chart, c.Deps.StemPitchTracks);
        var stemSound = new McpStemSoundTool(c.Ui, c.Chart, c.Deps.StemPitchTracks);
        var toneMatch = new McpToneMatchTool(c.Ui, c.Chart, c.Deps.StemPitchTracks, c.Deps.OfflineRig);
        return
        [
            Read<NoArgs>("get_beat_grid_alignment", "Compares the chart's notes with its own beat grid only, never with the audio: the move Tempo map > Align beat grid to notes suggests (offsetMs), how far the notes sit off the beats now and after it (median ms), and how many notes it counted; suggested false with too few. A chart can be seconds off the audio and still read 0 here: use get_audio_offsets for that. The alignBeatGrid step applies it.",
                (_, _) => tempo.BeatGridAlignmentAsync()),
            Read<EstimateBpmArgs>("estimate_bpm", "Tempo map > Estimate BPM: listens to the song audio (the whole song, or fromMs to toMs) and returns the tempo, its half and its double (null outside 30 to 400 BPM), fromMs and the beat it would start on. Changes nothing; the applyBpmEstimate step applies the tempo you pick. It can take a while.",
                (a, _) => tempo.EstimateBpmAsync(a)),
            Read<RecordingAlignmentArgs>("get_recording_alignment", "Tempo map > Fit the tab's tempo to the recording: matches the chart's notes against the song audio (the whole song, from fromMeasure on, or fromMs to toMs; keepAnchors, default true) and returns an alignment id with each section's measures, notes, confidence (0 to 1), mean shift in ms and whether the dialog would tick it. Changes nothing; the alignToRecording step applies it. It can take a while.",
                (a, _) => tempo.RecordingAlignmentAsync(a)),
            Read<AudioFeaturesArgs>("get_audio_features", "The audio itself, read from a spectrum. source: song (default) or a stem on disk (drums, bass, guitar, piano, vocals, other); fromMs to toMs, at most 120 s (default 30 s). Returns onsets (ms, strength) in band all, low (<150 Hz), mid (150 Hz-2 kHz) or high (>5 kHz); curve: true adds every band's onset strength per curveHopMs (default 10); pitchAt (ms list) adds the chroma, pitch class and note over pitchWindowMs. Never separates stems.",
                (a, _) => features.ReadAsync(a)),
            Read<TempoCurveArgs>("get_tempo_curve", "Beat tracking that follows the tempo, ramps and odd meters included: source and span as get_audio_features (drums are the best reference, bass when there are none); minBpm to maxBpm (default 50 to 300). Returns each beat (ms, local bpm, confidence, downbeat), the bars between suggested downbeats and the most common beatsPerBar. With stepsFromMeasure to stepsToMeasure, also the moveBeat and setBeat steps that put those measures' beats on the tracked ones (from the beat nearest firstBeatMs), for propose_steps. Changes nothing.",
                (a, _) => curve.ReadAsync(a)),
            Read<AudioOffsetsArgs>("get_audio_offsets", "Where the chart sits against the audio, per measure: one arrangement's notes (level as get_notes; fromMeasure to toMeasure) matched by search, within ±searchMs (default 10000), against a source's onsets (source and band as get_audio_features). Each row: chartMs, the matched onsetMs, offsetMs (audio minus chart) and confidence, or noMatch (with ambiguous and candidatesMs when the pattern repeats). jumps lists where the offset changes, so you can see where drift starts and check a fix; notes: true adds a row per note.",
                (a, _) => offsets.ReadAsync(a)),
            Read<StemNoteCheckArgs>("check_stem_notes", "Checks an arrangement's struck notes (level as get_notes; fromMeasure to toMeasure or fromMs to toMs) against a stem on disk (bass, guitar, ...), delayMs (default 40) after each attack: verdict ok, octave, pitch or silent, the note heard, dB of it and its octaves under the peak, and pluckOffsetMs (the pluck within pluckToleranceMs, default 70). Beyond offsetThresholdMs (20) timing is note, or bar when its measure shares the offset (beat map; offBars). sections: early/late; drift: median offset per 40 s. Flagged notes only unless all: true. Never separates stems.",
                (a, _) => stemNotes.ReadAsync(a)),
            Read<ProbeStemPitchArgs>("probe_stem_pitch", "Which pitch a stem on disk plays at one spot (at or ms): candidates (MIDI or note names like F#2) ranked by fundamental plus 2nd and 3rd partials in dB under the best, from windowFromMs to windowToMs after it (default 30 to 180), and the measured pitch in cents (YIN). slide: true adds the pitch every 20 ms over 300 ms, where a slide starts and settles.",
                (a, _) => stemProbe.ReadAsync(a)),
            Read<FindStemGapsArgs>("find_stem_gaps", "A stem's plucks with no chart note within toleranceMs (default 70; minStrength 0.5, minLengthMs 100), re-pluck when inside a held note, and chart notes with no pluck: legato, same-pitch or unexplained, each with the notes step that would split or merge it. Arguments as check_stem_notes.",
                (a, _) => stemGaps.ReadAsync(a)),
            Read<SuggestStemSustainsArgs>("suggest_stem_sustains", "Per struck note, how long a stem on disk rings it: until its pitch drops dropDb (default -20) under its start or the next note on its string. Lists notes whose sustain differs by over minDiffMs (default 150; all: true lists all); rings under minSustainMs (300) get none. step: the notes step setting them. Arguments as check_stem_notes.",
                (a, _) => stemSustains.ReadAsync(a)),
            Read<FindStemMutesArgs>("find_stem_mutes", "Hints for muted notes: a stem's hits (minStrength 0.5) with no stable pitch, kind pitched-note (the chart has a pitched note within toleranceMs, default 70) or no-note. Hits at chart mutes are only counted. Arguments as check_stem_notes.",
                (a, _) => stemMutes.ReadAsync(a)),
            Read<StemTechniqueHintsArgs>("stem_technique_hints", "Technique hints per struck note from a stem. kinds: slide, legato, bend, vibrato (pitch curve); accent, ghost (attack level vs its phrase); bass only: slap, pop (bright, sharp attack). Each hint: evidence, confidence, charted, edit; step adds the uncharted. Arguments as check_stem_notes.",
                (a, _) => stemTechniques.ReadAsync(a)),
            Read<CheckStemRhythmArgs>("check_stem_rhythm", "Per section, how an arrangement's attacks (level as get_notes; fromMeasure to toMeasure) agree with the kick and snare hits of a drum stem (stem, default drums) within toleranceMs (default 60; minStrength 0.3): agreement 0 to 1, the worst bars, and fitsBetter when another bar's or section's drums fit them better (copied from the wrong place).",
                (a, _) => stemRhythm.ReadAsync(a)),
            Read<GetStemSoundArgs>("get_stem_sound", "A stem's sound (default guitar) per section, or per phrase with by: phrase, for tone placement: drive (0 clean to 1), brightnessHz, modulation and echo (0 to 1, echoMs), and changes: where they jump, with the spot.",
                (a, _) => stemSound.ReadAsync(a)),
            Read<MatchToneArgs>("match_tone_to_recording", "Compares a tone (key) with the recording: plays the arrangement's notes (level as get_notes; fromMeasure to toMeasure, default all) through the tone offline and reads the result like get_stem_sound against a stem (default guitar). Returns distance (0 same to 1 far) and directions (more/less gain, treble, bass, mids, chorus, delay) for the whole stretch, each section (or phrase with by: phrase) and each measure. Changes nothing.",
                (a, _) => toneMatch.ReadAsync(a))
        ];
    }
}
