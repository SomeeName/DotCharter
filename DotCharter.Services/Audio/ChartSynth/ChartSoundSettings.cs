namespace DotCharter.Services.Audio.ChartSynth;

/// <summary>Where the chart's notes go while MIDI Out is on.</summary>
/// <param name="PluginPlays">The VST instrument plays them.</param>
/// <param name="SynthPlays">The built-in chart synth plays them.</param>
/// <param name="ExternalDevice">A MIDI output device the user picked receives them too.</param>
public readonly record struct ChartSoundRoute(bool PluginPlays, bool SynthPlays, bool ExternalDevice);

/// <summary>
///     The install settings behind the play-the-chart switch: which voice plays the chart
///     (ONE switch plays it: MIDI Out. A VST instrument plays that plugin; otherwise the
///     built-in guitar / bass voice, never the Windows GS Wavetable. A MIDI device picked
///     in Settings ▸ Audio still receives the notes alongside), the synth's tone source
///     and the MIDI offset. All three are install settings, not the project's.
/// </summary>
public sealed class ChartSoundSettings(IConfigurationService configService)
{
    /// <summary>The loaded VST instrument plays the chart (rather than the built-in voice).</summary>
    public bool PlaysInstrument(bool hasInstrumentVst) =>
        hasInstrumentVst && configService.LoadAppConfig().ChartSoundUsesInstrument;

    /// <summary>Puts the plugin, the built-in synth and the external device in step
    /// with MIDI Out and the instrument choice.</summary>
    public ChartSoundRoute Resolve(bool midiEnabled, bool hasInstrumentVst)
    {
        var plugin = PlaysInstrument(hasInstrumentVst);
        return new ChartSoundRoute(
            midiEnabled && plugin,
            midiEnabled && !plugin,
            midiEnabled && !plugin && ChoosesExternalMidiDevice());
    }

    private bool ChoosesExternalMidiDevice()
    {
        var cfg = configService.LoadAppConfig();
        return cfg.MidiOutputDevice >= 0 &&
               !cfg.MidiOutputDeviceName.Contains("Wavetable", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The synth's tone: the player's own rig instead of the chart's tones. Saved.</summary>
    public bool PlaysOwnRig => configService.LoadAppConfig().ChartSynthPlaysOwnRig;

    /// <summary>Saves the synth's tone source; false when it does not change.</summary>
    public bool SetPlaysOwnRig(bool value)
    {
        var cfg = configService.LoadAppConfig();
        if (cfg.ChartSynthPlaysOwnRig == value) return false;
        cfg.ChartSynthPlaysOwnRig = value;
        configService.SaveAppConfig(cfg);
        return true;
    }

    /// <summary>The MIDI offset's range, in milliseconds.</summary>
    public static double ClampMidiOffset(double value) => Math.Clamp(value, -500.0, 500.0);

    /// <summary>Saves the MIDI offset (persisted on the app config so the user only has
    /// to dial it in once per device); no write when it is unchanged.</summary>
    public void SaveMidiOffset(double value)
    {
        var cfg = configService.LoadAppConfig();
        if (Math.Abs(cfg.MidiDelayMs - value) < 0.001) return;
        cfg.MidiDelayMs = value;
        configService.SaveAppConfig(cfg);
    }

    /// <summary>The toolbar toggle's tooltip key: what the switch does, or why it cannot.</summary>
    public static string ToggleTipKey(bool canPlay, bool playsStandIn) =>
        !canPlay ? "Toolbar_ToggleChartSynth_Unavailable"
        : playsStandIn ? "Toolbar_ToggleChartSynth_StandIn"
        : "Toolbar_ToggleChartSynth_Hint";
}
