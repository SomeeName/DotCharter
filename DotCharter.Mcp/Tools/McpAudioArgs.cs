namespace DotCharter.Mcp.Tools;

/// <summary>
///     What <c>get_audio_features</c> reads: the source (<c>song</c>, or a stem such as drums, bass, guitar, piano, vocals,
///     other), the span (<c>fromMs</c> to <c>toMs</c>), the band its onsets are picked in, whether the strength curve comes
///     too and at what step, the times to read chroma and pitch at and over how long, and the weakest onset kept.
/// </summary>
internal sealed record AudioFeaturesArgs(string? Source = null, double? FromMs = null, double? ToMs = null, string? Band = null,
    bool? Curve = null, double? CurveHopMs = null, double[]? PitchAt = null, double? PitchWindowMs = null, double? MinStrength = null);

/// <summary>
///     What <c>get_tempo_curve</c> tracks: the source and span as <see cref="AudioFeaturesArgs" />, the band, the tempo
///     range, and optionally the measures (<c>stepsFromMeasure</c> to <c>stepsToMeasure</c>) whose beats are turned into
///     tempo-map steps, starting from the tracked beat nearest <c>firstBeatMs</c> (the first beat's own time when left out).
/// </summary>
internal sealed record TempoCurveArgs(string? Source = null, double? FromMs = null, double? ToMs = null, string? Band = null,
    double? MinBpm = null, double? MaxBpm = null, int? StepsFromMeasure = null, int? StepsToMeasure = null, double? FirstBeatMs = null);

/// <summary>
///     What <c>get_audio_offsets</c> compares: one arrangement (index AND name) on a level (the shown one when left out),
///     the measures (all when left out), the source and band as <see cref="AudioFeaturesArgs" />, how far either way a
///     shift is searched (<c>searchMs</c>), how much chart around each measure is matched (<c>contextMs</c>), and whether
///     each note gets its own row.
/// </summary>
internal sealed record AudioOffsetsArgs(int Arrangement, string ArrangementName, int? Level = null, int? FromMeasure = null, int? ToMeasure = null,
    string? Source = null, string? Band = null, double? SearchMs = null, double? ContextMs = null, bool? Notes = null);
