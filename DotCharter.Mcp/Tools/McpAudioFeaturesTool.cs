using DotCharter.Analysis.Features;
using DotCharter.Services.Audio.Features;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The recording behind an audio read: the song the transport plays, or a stem the project declares that is on disk
///     (<see cref="AudioFeatureStore.Resolve" />), and its features, read off the UI thread once per file version.
/// </summary>
internal static class McpAudioSource
{
    /// <summary>The source's name and features; a tool error when it has none or the app has no audio services.</summary>
    public static async Task<(AudioFeatureSource Source, AudioFeatureAnalyzer Features)> LoadAsync(IUiDispatcher ui, IMcpOpenChart chart,
        McpTempoSources? sources, AudioFeatureStore store, string? source, CancellationToken cancellationToken)
    {
        var (song, stems, projectPath, audioFile) = await ui.InvokeAsync(() =>
        {
            var project = McpChartScope.RequireProject(chart);
            var tempo = sources ?? throw new McpToolException("the audio reads are not available in this DotCharter");
            var declared = project.Stems.Select(s => new Stem { Name = s.Name, Path = s.Path, Offset = s.Offset }).ToList();
            return (tempo.AudioPath(), declared, chart.ProjectPath, chart.AudioFile);
        });
        return await Task.Run(() =>
        {
            AudioFeatureSource found;
            try
            {
                found = AudioFeatureStore.Resolve(source, song, stems, projectPath.Length > 0 ? projectPath : null, audioFile);
            }
            catch (InvalidOperationException ex)
            {
                throw new McpToolException(ex.Message);
            }

            try
            {
                return (found, store.Read(found.Path, cancellationToken));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException)
            {
                throw new McpToolException($"the {found.Name} audio could not be read: {ex.Message}");
            }
        }, cancellationToken);
    }

    /// <summary>A note name such as <c>A3</c> (MIDI 57), or null for -1.</summary>
    public static string? NoteName(int midi) => midi < 0 ? null : $"{PitchClassName(midi % 12)}{midi / 12 - 1}";

    /// <summary>A pitch class name, index 0 = C; null for -1.</summary>
    public static string? PitchClassName(int pitchClass) => pitchClass < 0 ? null : Names[pitchClass];

    private static readonly string[] Names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];
}

/// <summary>
///     <c>get_audio_features</c>: what one source sounds like over a time range: picked onsets, the onset-strength
///     curve in four bands (paged by the server's pager), and chroma with a pitch estimate at given times. It reads stems
///     already on disk and never separates.
/// </summary>
internal sealed class McpAudioFeaturesTool(IUiDispatcher ui, IMcpOpenChart chart, McpTempoSources? sources, AudioFeatureStore store)
{
    /// <summary>The longest span one call reads.</summary>
    public const double MaxSpanMs = 120_000;

    /// <summary>The span read when <c>toMs</c> is left out.</summary>
    public const double DefaultSpanMs = 30_000;

    /// <summary>The most times one call reads pitch at.</summary>
    public const int MaxPitchTimes = 64;

    public async Task<object> ReadAsync(AudioFeaturesArgs args, CancellationToken cancellationToken = default)
    {
        var band = Band(args.Band);
        var hop = args.CurveHopMs ?? 10;
        if (hop is < AudioFeatureAnalyzer.HopMs or > 1000) throw new McpToolException($"curveHopMs must be {AudioFeatureAnalyzer.HopMs} to 1000");
        var window = args.PitchWindowMs ?? 100;
        if (window is < AudioFeatureAnalyzer.PitchHopMs or > 2000) throw new McpToolException($"pitchWindowMs must be {AudioFeatureAnalyzer.PitchHopMs} to 2000");
        if (args.PitchAt is { Length: > MaxPitchTimes }) throw new McpToolException($"pitchAt takes at most {MaxPitchTimes} times a call");
        if (args.MinStrength is < 0 or > 10) throw new McpToolException("minStrength must be 0 to 10");

        var (source, features) = await McpAudioSource.LoadAsync(ui, chart, sources, store, args.Source, cancellationToken);
        var (from, to) = Span(args.FromMs, args.ToMs, features.DurationMs);
        var onsets = features.Onsets(band, from, to, (float)(args.MinStrength ?? 0.12));
        object? curve = null;
        if (args.Curve == true)
        {
            var bands = Enum.GetValues<AudioFeatureBand>().Select(b => features.Curve(b, from, to, hop)).ToArray();
            curve = new
            {
                hopMs = hop,
                columns = new[] { "ms", "all", "low", "mid", "high" },
                rows = Enumerable.Range(0, bands[0].Length).Select(i => new object[]
                {
                    Math.Round(from + i * hop, 1), Round(bands[0][i]), Round(bands[1][i]), Round(bands[2][i]), Round(bands[3][i])
                }).ToList()
            };
        }

        return new
        {
            source = source.Name,
            fromMs = Math.Round(from, 1),
            toMs = Math.Round(to, 1),
            audioLengthMs = Math.Round(features.DurationMs),
            band = band.ToString().ToLowerInvariant(),
            bands = new { lowBelowHz = AudioFeatureAnalyzer.LowBandHz, midHz = new[] { AudioFeatureAnalyzer.LowBandHz, AudioFeatureAnalyzer.MidBandHz }, highAboveHz = AudioFeatureAnalyzer.HighBandHz },
            strengthScale = "1 = the source's 99th percentile of that band",
            onsets = onsets.Select(o => new { ms = Math.Round(o.TimeMs, 1), strength = Round(o.Strength) }).ToList(),
            curve,
            pitch = args.PitchAt?.Select(at =>
            {
                var reading = features.PitchAt(at, at + window);
                return new
                {
                    atMs = at,
                    windowMs = window,
                    pitchClass = McpAudioSource.PitchClassName(reading.PitchClass),
                    midi = reading.Midi < 0 ? (int?)null : reading.Midi,
                    note = McpAudioSource.NoteName(reading.Midi),
                    confidence = reading.Confidence,
                    chroma = reading.Chroma.Select(Round).ToArray()
                };
            }).ToList()
        };
    }

    /// <summary>The span to read: <c>fromMs</c> (0) to <c>toMs</c> (<see cref="DefaultSpanMs" /> later), inside the recording.</summary>
    public static (double From, double To) Span(double? fromMs, double? toMs, double durationMs)
    {
        var from = fromMs ?? 0;
        var to = toMs ?? Math.Min(durationMs, from + DefaultSpanMs);
        if (from < 0 || to <= from) throw new McpToolException("fromMs must be 0 or more and before toMs");
        if (to - from > MaxSpanMs) throw new McpToolException($"read at most {MaxSpanMs / 1000:0} s a call; page on with fromMs");
        if (from >= durationMs) throw new McpToolException($"fromMs is past the end of the audio ({durationMs:0} ms)");
        return (from, Math.Min(to, durationMs));
    }

    /// <summary>A band by name (all, low, mid, high); all when left out.</summary>
    public static AudioFeatureBand Band(string? name) =>
        string.IsNullOrWhiteSpace(name) ? AudioFeatureBand.All
        : Enum.TryParse<AudioFeatureBand>(name, ignoreCase: true, out var band) && Enum.IsDefined(band) && !int.TryParse(name, out _) ? band
        : throw new McpToolException("band must be all, low, mid or high");

    private static double Round(float value) => Math.Round(value, 3);
}
