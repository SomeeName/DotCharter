using DotCharter.Mcp;
using DotCharter.Tone.Audio.ChartSynth;
using DotCharter.Tone.Audio.Equalizer;
using DotCharter.Presentation.Shared;

namespace DotCharter.UI.ViewModels.Editor.Inspector;

/// <summary>
///     The Mixer tab's app and session settings for the MCP tools (<see cref="IMcpMixer" />). Every change goes through the
///     tab's own view-model setters, so the save, the engine push and the replay on an engine rebuild are the tab's, not a
///     second copy: the instrument pickers (<see cref="ChartSynthInstrumentViewModel" />), the Instrument routing card
///     (<see cref="ChartSoundRoutingViewModel" />), the EQ module (<see cref="EqModuleViewModel" />) and the stem strips
///     (<see cref="StemTrackViewModel" />). The view models are resolved on first use, so the server costs nothing at start.
/// </summary>
internal sealed class MixerMcpBridge(Func<TransportViewModel> transport, Func<StemMixerViewModel> stems) : IMcpMixer
{
    private const string Original = "original";

    public McpMixerState Read()
    {
        var t = transport();
        var synth = t.ChartSynthInstrument;
        return new McpMixerState(Instrument(synth, bass: false), Instrument(synth, bass: true),
            synth.OverridingToneName, Routing(t.SoundRouting), Eq(t.Eq),
            [.. stems().Tracks.Select(s => new McpStemState(StemName(s), LevelDb(s.VolumeLinear), s.IsMuted, s.IsSolo))]);
    }

    public string? SetInstrument(bool bass, ChartSynthModel? model, ChartSynthPickup? pickup, bool? coilSplit)
    {
        var synth = transport().ChartSynthInstrument;
        var family = bass ? "bass" : "guitar";
        var models = bass ? synth.BassModels : synth.GuitarModels;
        if (models.Count == 0) return "the chart synth's instrument list has not loaded (or this app has no chart synth); try again";
        if (coilSplit is not null && bass) return "only the guitar has a coil split";

        // Check everything against the model the instrument will END UP with before changing anything,
        // so a bad pickup or coil split never leaves the model switched on its own.
        ChartSynthChoice<ChartSynthModel>? modelChoice = null;
        if (model is { } m && (modelChoice = models.FirstOrDefault(c => c.Value == m)) is null)
            return $"{m} is not a {family} model here; get_mixer lists them";
        var target = modelChoice?.Value ?? (bass ? synth.SelectedBassModel : synth.SelectedGuitarModel)?.Value;
        var info = target is { } t ? synth.InfoForModel(t) : null;
        if (pickup is { } p && info is not null && !info.Pickups.Contains(p)) return $"the {family} model has no {p} pickup; get_mixer lists them";
        if (coilSplit is not null && info is not null && !info.HasCoilSplit) return "the guitar model has no humbucker to split";

        if (modelChoice is not null)
        {
            if (bass) synth.SelectedBassModel = modelChoice;
            else synth.SelectedGuitarModel = modelChoice;
        }

        if (pickup is { } q)
        {
            var pickups = bass ? synth.BassPickups : synth.GuitarPickups;
            if (pickups.FirstOrDefault(c => c.Value == q) is not { } choice) return $"the {family} model has no {q} pickup; get_mixer lists them";
            if (bass) synth.SelectedBassPickup = choice;
            else synth.SelectedGuitarPickup = choice;
        }

        if (coilSplit is not { } split) return null;
        if (!synth.GuitarHasCoilSplit) return "the guitar model has no humbucker to split";
        synth.GuitarCoilSplit = split;
        return null;
    }

    public string? SetSoundRouting(ChartSoundSource? source, ChartSoundSeatRoute? seatRoute)
    {
        var routing = transport().SoundRouting;
        if (source is { } s)
        {
            if (!Enum.IsDefined(s)) return $"{s} is not a sound source";
            if (ChartSoundRouting.UsesInstrument(s) && !routing.CanUseMyInstrument) return NoInstrument;
            if (s == ChartSoundSource.InstrumentThroughRig && !routing.CanUseInstrumentThroughRig) return Sandboxed;
            routing.Source = s;
            if (routing.Source != s) return $"the Mixer tab did not take {s}";
        }

        if (seatRoute is not { } route) return null;
        if (!routing.CanRouteToSeats) return OneInput;
        routing.SeatRoute = route;
        return null;
    }

    public string? SetEq(McpEqChange change)
    {
        var eq = transport().Eq;
        if (!eq.IsLive) return "the audio engine has no parametric EQ yet (it is built when audio loads)";
        if (EqRefusal(change) is { } refusal) return refusal;
        if (change.Enabled is { } on) eq.IsSectionEnabled = on;
        if (change.Preset is { } preset) eq.SelectedPresetKey = preset;
        if (change.Route is { } route) eq.Route = route;
        if (change.TrimDb is { } trim) eq.TrimDb = trim;
        if (change.Band is { } band) SetBand(eq, band - 1, change);
        return null;
    }

    public string? SetStem(string stem, double? levelDb, bool? muted, bool? solo)
    {
        var track = stems().Tracks.FirstOrDefault(s => string.Equals(StemName(s), stem?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (track is null) return $"there is no stem named \"{stem}\"; get_mixer lists them";
        if (levelDb is { } db && double.IsNaN(db)) return "levelDb is not a number";
        if (solo is true && track.IsMasterMix) return "the original mix has no solo";
        if (levelDb is { } level) track.VolumeLinear = LevelScale.DbToGain(level); // clamped to the fader: -60 (silent) to +6 dB
        if (muted is { } mute) track.IsMuted = mute;
        if (solo is { } s) track.IsSolo = s;
        return null;
    }

    private const string NoInstrument = "no VST instrument is loaded, so the Mixer tab cannot use my instrument";
    private const string Sandboxed = "the VST instrument runs in the plugin sandbox, so it cannot go through the rig";
    private const string OneInput = "the engine has one live input, so the guitar seat plays the chart sound whatever the route says";

    private static McpInstrumentState? Instrument(ChartSynthInstrumentViewModel synth, bool bass)
    {
        var model = bass ? synth.SelectedBassModel : synth.SelectedGuitarModel;
        var pickup = bass ? synth.SelectedBassPickup : synth.SelectedGuitarPickup;
        if (model is null || pickup is null) return null;
        return new McpInstrumentState(model.Value, pickup.Value, !bass && synth.GuitarCoilSplit, !bass && synth.GuitarHasCoilSplit,
            [.. (bass ? synth.BassModels : synth.GuitarModels).Select(c => c.Value)],
            [.. (bass ? synth.BassPickups : synth.GuitarPickups).Select(c => c.Value)]);
    }

    private static McpRoutingState Routing(ChartSoundRoutingViewModel r) => new(r.Source, r.SeatRoute, r.CanUseMyInstrument,
        r.CanUseInstrumentThroughRig, r.CanChooseSeatRoute,
        !r.CanUseMyInstrument ? NoInstrument : !r.CanUseInstrumentThroughRig ? Sandboxed : "",
        !r.CanRouteToSeats ? OneInput
        : r.Source == ChartSoundSource.SongTones ? "under song tones the chart sound plays into the guitar seat (the route is kept for the next source)"
        : r.Source == ChartSoundSource.MyInstrument ? "my instrument plays after the mix, through no rig (the route is kept for the next source)"
        : "");

    private static McpEqState Eq(EqModuleViewModel eq) => new(eq.IsLive, eq.IsSectionEnabled, eq.SelectedPresetKey, eq.Route, eq.TrimDb,
        [.. eq.Section.Bands.Select((b, i) => new McpEqBandState(i + 1, b.Enabled, b.Type, b.FrequencyHz, b.GainDb, b.Q))], EqPresets.Keys);

    private static string? EqRefusal(McpEqChange c)
    {
        if (c.Preset is { } p && !EqPresets.Keys.Contains(p)) return $"there is no EQ preset \"{p}\"; get_mixer lists them";
        if (c.TrimDb is { } trim && !(Math.Abs(trim) <= EqLimits.MaxTrimDb)) return $"trimDb is -{EqLimits.MaxTrimDb} to +{EqLimits.MaxTrimDb}";
        var bandField = c.BandEnabled is not null || c.Type is not null || c.FrequencyHz is not null || c.GainDb is not null || c.Q is not null;
        if (c.Band is null) return bandField ? "a band field needs band (1 to 6)" : null;
        if (c.Band is < 1 or > EqLimits.BandCount) return $"band is 1 to {EqLimits.BandCount}";
        if (!bandField) return "band needs a band field to change";
        if (c.FrequencyHz is { } hz && !(hz >= EqLimits.MinFrequencyHz && hz <= EqLimits.MaxFrequencyHz))
            return $"frequencyHz is {EqLimits.MinFrequencyHz} to {EqLimits.MaxFrequencyHz}";
        if (c.GainDb is { } gain && !(Math.Abs(gain) <= EqLimits.MaxGainDb)) return $"gainDb is -{EqLimits.MaxGainDb} to +{EqLimits.MaxGainDb}";
        return c.Q is { } q && !(q >= EqLimits.MinQ && q <= EqLimits.MaxQ) ? $"q is {EqLimits.MinQ} to {EqLimits.MaxQ}" : null;
    }

    // The band card's own setters, on the band the chip row selects.
    private static void SetBand(EqModuleViewModel eq, int index, McpEqChange c)
    {
        eq.SelectedIndex = index;
        if (c.Type is { } type) eq.SelectedBandType = type;
        if (c.FrequencyHz is { } hz) eq.SelectedFrequencyNormalized = EqCurve.FrequencyToNormalized(hz);
        if (c.GainDb is { } gain) eq.SelectedGainDb = gain;
        if (c.Q is { } q) eq.SelectedQNormalized = EqCurve.QToNormalized(q);
        if (c.BandEnabled is { } on) eq.SetBandEnabled(index, on);
    }

    private static string StemName(StemTrackViewModel track) => track.IsMasterMix ? Original : track.Name;

    private static double LevelDb(double linear) => Math.Round(LevelScale.GainToFaderDb(linear), 2);
}
