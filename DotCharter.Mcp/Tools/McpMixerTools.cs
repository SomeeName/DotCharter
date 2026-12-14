using DotCharter.Tone.Audio.ChartSynth;
using DotCharter.Tone.Audio.Equalizer;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary><c>set_synth_instrument</c>: the guitar's or the bass's model, pickup and coil split.</summary>
internal sealed record SetSynthInstrumentArgs(McpInstrumentFamily Family, ChartSynthModel? Model = null, ChartSynthPickup? Pickup = null,
    bool? CoilSplit = null);

/// <summary>Which instrument card a change is for.</summary>
internal enum McpInstrumentFamily
{
    /// <summary>The guitar card.</summary>
    Guitar,

    /// <summary>The bass card.</summary>
    Bass
}

/// <summary><c>set_sound_routing</c>: the Sound source and Route instrument.</summary>
internal sealed record SetSoundRoutingArgs(ChartSoundSource? Source = null, ChartSoundSeatRoute? SeatRoute = null);

/// <summary><c>set_eq</c>: the section switches and one band (1-based).</summary>
internal sealed record SetEqArgs(bool? Enabled = null, string? Preset = null, EqRoute? Route = null, double? TrimDb = null, int? Band = null,
    bool? BandEnabled = null, EqBandType? Type = null, double? FrequencyHz = null, double? GainDb = null, double? Q = null);

/// <summary><c>set_stem</c>: one strip's level in dB, mute and solo.</summary>
internal sealed record SetStemArgs(string Stem, double? LevelDb = null, bool? Muted = null, bool? Solo = null);

/// <summary>
///     <c>get_mixer</c> and the Mixer tab's direct tools. The chart synth's play style is project state, so it is read here
///     and changed through the <c>setSynthPlayStyle</c> step; the instrument, the routing, the EQ and the stem strips are app
///     and session settings the Mixer tab applies at once with no undo step, so these tools apply them at once too, through
///     <see cref="IMcpMixer" /> (the tab's own setters).
/// </summary>
internal sealed class McpMixerTools(IUiDispatcher ui, IMcpOpenChart chart, IMcpMixer? mixer)
{
    /// <summary>Said with every applied change, so the client knows it skipped the review.</summary>
    public const string AppliedNote = "applied at once, as the Mixer tab does; this is an app or session setting, not a chart edit, so it is not a proposal and has no undo step";

    public Task<object> ReadAsync() => ui.InvokeAsync<object>(() =>
    {
        var project = McpChartScope.RequireProject(chart);
        return new
        {
            playStyle = new { guitar = Rules(project.SynthPlayStyle.Guitar), bass = Rules(project.SynthPlayStyle.Bass) },
            mixer = mixer?.Read()
        };
    });

    public Task<object> InstrumentAsync(SetSynthInstrumentArgs a) =>
        Apply(m => m.SetInstrument(a.Family == McpInstrumentFamily.Bass, a.Model, a.Pickup, a.CoilSplit),
            a.Model is null && a.Pickup is null && a.CoilSplit is null);

    public Task<object> RoutingAsync(SetSoundRoutingArgs a) =>
        Apply(m => m.SetSoundRouting(a.Source, a.SeatRoute), a.Source is null && a.SeatRoute is null);

    public Task<object> EqAsync(SetEqArgs a)
    {
        var change = new McpEqChange(a.Enabled, a.Preset, a.Route, a.TrimDb, a.Band, a.BandEnabled, a.Type, a.FrequencyHz, a.GainDb, a.Q);
        return Apply(m => m.SetEq(change), change == new McpEqChange(Band: a.Band));
    }

    public Task<object> StemAsync(SetStemArgs a) =>
        Apply(m => m.SetStem(a.Stem, a.LevelDb, a.Muted, a.Solo), a.LevelDb is null && a.Muted is null && a.Solo is null);

    private Task<object> Apply(Func<IMcpMixer, string?> set, bool empty) => ui.InvokeAsync<object>(() =>
    {
        McpChartScope.RequireProject(chart);
        if (mixer is null) throw new McpToolException("this app has no mixer here");
        if (empty) throw new McpToolException("the call changes nothing; send at least one setting");
        if (set(mixer) is { } refusal) throw new McpToolException(refusal);
        return new { status = "applied", note = AppliedNote, mixer = mixer.Read() };
    });

    private static object Rules(ChartSynthPlayRules r) => new
    {
        handShapesRing = r.HandShapesRing,
        holdSingleNoteGaps = r.HoldSingleNoteGaps,
        singleNoteGap = r.SingleNoteGapDivisor,
        holdChordGaps = r.HoldChordGaps,
        chordGap = r.ChordGapDivisor
    };
}
