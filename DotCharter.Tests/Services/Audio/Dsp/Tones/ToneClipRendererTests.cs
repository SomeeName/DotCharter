using DotCharter.Services.Ai.Match;
using DotCharter.Services.Audio.Dsp.Tones;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;

namespace DotCharter.Tests.Services.Audio.Dsp.Tones;

/// <summary>
///     The tone clip renderer (#1384) over a fake offline host: the same clip through two tone versions gives
///     different files, the hotter one louder and brighter; no DI means the stock riff, and it says so; every render
///     goes through the offline host it was given; an unavailable host writes nothing.
/// </summary>
public sealed class ToneClipRendererTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dc-toneclip-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void More_gain_gives_a_louder_brighter_clip_in_a_different_file()
    {
        var host = new DriveHost();
        var clips = new ToneClipRenderer(host).Render(ToneClipSource.Stock(2),
            [new ToneClipVersion("current", Drive(0)), new ToneClipVersion("proposed", Drive(18))], _folder, "crunch");

        Assert.Equal(["input", "current", "proposed"], clips.Select(c => c.Label));
        var current = clips[1];
        var proposed = clips[2];
        Assert.NotEqual(File.ReadAllBytes(current.Path), File.ReadAllBytes(proposed.Path));
        Assert.True(proposed.Summary.RmsDb > current.Summary.RmsDb + 3, $"{proposed.Summary.RmsDb} vs {current.Summary.RmsDb}");
        Assert.True(proposed.Summary.CentroidHz > current.Summary.CentroidHz, $"{proposed.Summary.CentroidHz} vs {current.Summary.CentroidHz}");
        Assert.True(proposed.Summary.Bands[^1].LevelDb > current.Summary.Bands[^1].LevelDb);
        Assert.Equal(5, current.Summary.Bands.Count);
        Assert.True(host.Renders >= 2, "the renders did not go through the offline host");
    }

    [Fact]
    public void Without_a_DI_the_stock_riff_is_the_input_and_says_so()
    {
        var source = ToneClipSource.Stock(1.5);

        var clips = new ToneClipRenderer(new DriveHost()).Render(source, [new ToneClipVersion("current", Drive(0))], _folder, "clean");

        Assert.Equal(ToneClipSourceKind.Stock, source.Kind);
        Assert.Contains("stock riff", source.Description, StringComparison.Ordinal);
        Assert.Equal(ToneClipSignal.Riff(1.5), source.Mono);
        Assert.Equal(72_000, source.Mono.Length);
        var wav = File.ReadAllBytes(clips[0].Path);
        Assert.Equal((2, ToneClipSignal.SampleRate, 72_000 * 4),
            (BitConverter.ToUInt16(wav, 22), BitConverter.ToInt32(wav, 24), BitConverter.ToInt32(wav, 40)));
        Assert.InRange(clips[0].Summary.PeakDb, -9.5, -8.5);
    }

    [Fact]
    public void An_unavailable_host_refuses_and_writes_nothing()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            new ToneClipRenderer(new DriveHost { Available = false }).Render(ToneClipSource.Stock(1), [new ToneClipVersion("current", Drive(0))], _folder, "x"));

        Assert.Contains("not available", error.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(_folder));
    }

    [Fact]
    public void The_summary_reads_a_full_scale_sine_at_its_frequency()
    {
        var sine = Enumerable.Range(0, 48_000).Select(i => MathF.Sin(2 * MathF.PI * 1000 * i / 48_000f)).ToArray();

        var summary = ToneClipSummary.Measure(sine, sine, 48_000);

        Assert.InRange(summary.PeakDb, -0.1, 0.01);
        Assert.InRange(summary.RmsDb, -3.2, -2.8);
        Assert.InRange(summary.CentroidHz, 900, 1100);
        Assert.Equal("mid", summary.Bands.MaxBy(b => b.LevelDb)!.Name);
    }

    private static DcRigPreset Drive(float gainDb) =>
        new([new DcRigModule(DcRigTargetCatalog.Gain, new Dictionary<string, float> { ["gainDb"] = gainDb })]);

    /// <summary>A stand-in for the offline engine: a tanh drive whose gain is the rig's gain module.</summary>
    private sealed class DriveHost : IOfflineRigHost
    {
        public bool Available { get; init; } = true;

        public int Renders { get; private set; }

        public bool IsAvailable => Available;

        public string Describe() => "fake drive";

        public void Render(DcRigPreset rig, float[] left, float[] right, int sampleRate)
        {
            var gainDb = rig.Modules.FirstOrDefault(m => m.ModuleTypeId == DcRigTargetCatalog.Gain)?.Params["gainDb"] ?? 0f;
            if (rig.Modules.Count == 0) return;
            Renders++;
            var gain = MathF.Pow(10, gainDb / 20);
            for (var i = 0; i < left.Length; i++)
            {
                left[i] = MathF.Tanh(gain * left[i]);
                right[i] = MathF.Tanh(gain * right[i]);
            }
        }

        public void Dispose()
        {
        }
    }
}
