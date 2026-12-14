using DotCharter.Services.Ai.Match;
using DotCharter.Services.Audio.Coordination;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Tones;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Dsp.Spectrum;
using DotCharter.Tone.Audio.Dsp.Tones;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     <c>get_tone_summary</c> and <c>get_tone_levels</c>: what a tone sounds like and how loud a song's
///     tones play against each other, both MEASURED on the device-less offline engine (<see cref="IOfflineRigHost" />),
///     never the live audio device, so nothing plays aloud. The tones are read on the UI thread, the renders run off
///     it. Read-only: a level change is applied with <c>propose_tone_edit</c>, whose arguments each row carries.
/// </summary>
internal sealed class McpToneSoundTools(IUiDispatcher ui, IMcpOpenChart chart, IOfflineRigHost? host)
{
    public async Task<object> SummaryAsync(ToneSummaryArgs a)
    {
        var tone = await ui.InvokeAsync(() => Tones([a.Key]).Single());
        var summary = await Task.Run(() => ToneSoundSummarizer.Summarize(tone.Rig, host!))
                      ?? throw new McpToolException("the offline tone renderer could not render the tone; " + host!.Describe());
        return new
        {
            key = tone.Key,
            eqCurve = summary.EqCurve.Select(p => new { hz = p.Hz, db = p.Db }).ToList(),
            gainDb = summary.GainDb,
            harmonicsPercent = summary.HarmonicsPercent,
            mainDrive = summary.MainDrive is { } main ? Drive(main) : null,
            drive = summary.Drive.Select(Drive).ToList(),
            modulation = summary.Modulation.Select(Effect).ToList(),
            echo = summary.Echo.Select(Effect).ToList(),
            note = "Measured offline through the tone as converted for DotCharter's rig: the EQ curve is white noise through the chain " +
                   "without its modulation and echo (dB against the curve's median), the drive is a 223 Hz test tone through each unit in turn " +
                   "(each unit alone, at the level it gets in the chain: it counts when it turns 2 % or more of the tone into harmonics), the gain is the calibration phrase in and out. " +
                   "Modulation and echo are read from their knobs (0 to 1 of each knob's range). index is the unit's place in the rig."
        };
    }

    public async Task<object> LevelsAsync(ToneLevelsArgs a)
    {
        var tones = await ui.InvokeAsync(() => Tones(a.Keys));
        var meter = new RenderedToneLoudnessMeter(host!);
        var inputs = new List<ToneLevelInput>();
        foreach (var tone in tones)
        {
            var loudness = await meter.MeasureAsync(tone.Rig.Modules)
                           ?? throw new McpToolException("the offline tone renderer could not render the tones; " + host!.Describe());
            inputs.Add(new ToneLevelInput(tone.Key, tone.VolumeDb, loudness));
        }

        var plan = ToneLevelPlan.For(inputs);
        var revisions = tones.ToDictionary(t => t.Key, t => t.Revision, StringComparer.Ordinal);
        return new
        {
            clip = "the calibration phrase: 7 s of guitar at -18 dBFS peak, the clip DotCharter levels its tones with",
            targetLufs = double.IsFinite(plan.TargetLufs) ? plan.TargetLufs : (double?)null,
            spreadDb = plan.SpreadDb,
            spreadAfterDb = plan.SpreadAfterDb,
            tones = plan.Tones.Select(r => new
            {
                key = r.Key,
                lufs = r.ChainLufs,
                peakDbfs = r.PeakDbfs,
                truePeakDbtp = r.TruePeakDbtp,
                volumeDb = r.VolumeDb,
                levelLufs = r.LevelLufs,
                changeDb = r.ChangeDb,
                suggestedVolumeDb = r.SuggestedVolumeDb,
                levelAfterLufs = r.LevelAfterLufs,
                proposeToneEdit = r.SuggestedVolumeDb == r.VolumeDb ? null : new { key = r.Key, revision = revisions[r.Key], volumeDb = r.SuggestedVolumeDb }
            }).ToList(),
            silent = tones.Select(t => t.Key).Except(plan.Tones.Select(r => r.Key), StringComparer.Ordinal).ToList(),
            note = "lufs and the peaks are the tone's chain alone; levelLufs is where it plays in the game with its Volume (more negative " +
                   "is louder, 1 dB per dB, from -0.5 to -36). changeDb is the loudness change that brings it to the median of these tones, " +
                   "suggestedVolumeDb the Volume that makes it. Apply one with propose_tone_edit and the arguments in proposeToneEdit."
        };
    }

    private List<ToneJob> Tones(IReadOnlyList<string>? keys)
    {
        var project = McpChartScope.RequireProject(chart);
        if (host is null || !host.IsAvailable) throw new McpToolException("the offline tone renderer is not available in this build");
        var definitions = keys is null
            ? project.ToneDefinitions.ToList()
            :
            [
                .. keys.Select(k => project.ToneDefinitions.FirstOrDefault(d => ToneKeyEdits.Same(d.Key, k))
                                    ?? throw new McpToolException($"the project has no tone with the key \"{k}\"; see get_tones"))
            ];
        if (definitions.Count == 0) throw new McpToolException("the project has no tones; see get_tones");
        return
        [
            .. definitions.Select(d => RsToneJsonParser.TryParse(d.Json, out var tone)
                ? new ToneJob(d.Key, ToneRevisions.Of(d), tone!.VolumeDb, new RsToneConverter().ConvertFilled(tone, out _))
                : throw new McpToolException($"the body of the tone \"{d.Key}\" cannot be read"))
        ];
    }

    private static object Drive(ToneDriveStage d) => new { index = d.Index, module = d.ModuleTypeId, harmonicsPercent = d.HarmonicsPercent, gainDb = d.GainDb };

    private static object Effect(ToneEffectSummary e) => new { index = e.Index, module = e.ModuleTypeId, depth = e.Depth, mix = e.Mix, rateHz = e.RateHz, timeMs = e.TimeMs };

    private sealed record ToneJob(string Key, long Revision, float VolumeDb, DcRigPreset Rig);
}
