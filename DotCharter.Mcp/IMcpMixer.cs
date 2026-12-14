using DotCharter.Tone.Audio.ChartSynth;
using DotCharter.Tone.Audio.Equalizer;

namespace DotCharter.Mcp;

/// <summary>
///     The inspector Mixer tab's app and session settings, as the MCP tools see them: the chart synth's instrument (the player
///     profile's, or a playing song tone's override), the sound routing, the parametric EQ and the stem mixer strips. None of
///     them is an undoable chart edit in the editor, so a change applies at once through the Mixer tab's own setters. Called
///     on the UI thread only. Each setter answers null when it applied, or the reason it did not.
/// </summary>
public interface IMcpMixer
{
    /// <summary>What the Mixer tab shows now.</summary>
    McpMixerState Read();

    /// <summary>The instrument card's model, pickup and coil split for the guitar or the bass; a null field stays.</summary>
    string? SetInstrument(bool bass, ChartSynthModel? model, ChartSynthPickup? pickup, bool? coilSplit);

    /// <summary>The Instrument routing card's Sound source and Route instrument; a null field stays.</summary>
    string? SetSoundRouting(ChartSoundSource? source, ChartSoundSeatRoute? seatRoute);

    /// <summary>The EQ module's section switches, preset, route, trim and one band; a null field stays.</summary>
    string? SetEq(McpEqChange change);

    /// <summary>One stem strip's fader (dB), mute and solo; a null field stays.</summary>
    string? SetStem(string stem, double? levelDb, bool? muted, bool? solo);
}

/// <summary>What the Mixer tab shows: instrument, routing, EQ and stems.</summary>
public sealed record McpMixerState(McpInstrumentState? Guitar, McpInstrumentState? Bass, string? InstrumentSetByTone,
    McpRoutingState Routing, McpEqState Eq, IReadOnlyList<McpStemState> Stems);

/// <summary>One instrument card: the model, pickup and coil split, and what the pickers offer.</summary>
public sealed record McpInstrumentState(ChartSynthModel Model, ChartSynthPickup Pickup, bool CoilSplit, bool HasCoilSplit,
    IReadOnlyList<ChartSynthModel> Models, IReadOnlyList<ChartSynthPickup> Pickups);

/// <summary>The Instrument routing card, with why a choice is unavailable (empty while it is live).</summary>
public sealed record McpRoutingState(ChartSoundSource Source, ChartSoundSeatRoute SeatRoute, bool CanUseMyInstrument,
    bool CanUseInstrumentThroughRig, bool CanChooseSeatRoute, string SourceUnavailable, string SeatRouteUnavailable);

/// <summary>The EQ module: live in this engine, on, preset (null: custom), route, trim and the six bands.</summary>
public sealed record McpEqState(bool Live, bool Enabled, string? Preset, EqRoute Route, double TrimDb, IReadOnlyList<McpEqBandState> Bands,
    IReadOnlyList<string> Presets);

/// <summary>One EQ band (1-based).</summary>
public sealed record McpEqBandState(int Band, bool Enabled, EqBandType Type, double FrequencyHz, double GainDb, double Q);

/// <summary>One stem strip; <c>original</c> is the song's own mix.</summary>
public sealed record McpStemState(string Name, double LevelDb, bool Muted, bool Solo);

/// <summary>An EQ change: a null field stays. <see cref="Band" /> (1-based) names the band the band fields edit.</summary>
public sealed record McpEqChange(
    bool? Enabled = null,
    string? Preset = null,
    EqRoute? Route = null,
    double? TrimDb = null,
    int? Band = null,
    bool? BandEnabled = null,
    EqBandType? Type = null,
    double? FrequencyHz = null,
    double? GainDb = null,
    double? Q = null);
