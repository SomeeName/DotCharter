using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Dsp.Spectrum;

namespace DotCharter.Tests.Audio.Dsp.Spectrum;

/// <summary>
///     The sound summary (#1603) over a renderer whose units are known exactly (<see cref="KnownChainRenderer" />): a
///     chain with one overdrive, a +9 dB peak at 1 kHz and a chorus must return that curve, name the overdrive as its
///     only drive stage (the EQ after it reshapes harmonics but makes none), and report the chorus from its knobs.
/// </summary>
public sealed class ToneSoundSummarizerTests
{
    private static DcRigModule Module(string id, params (string Key, float Value)[] knobs) =>
        new(id, knobs.ToDictionary(k => k.Key, k => k.Value));

    private static readonly DcRigModule Overdrive = Module("overdrive", ("drive", 1f));
    private static readonly DcRigModule PeakAt1K = Module("eq", ("midFreq", 1000f), ("midGainDb", 9f), ("midQ", 1f));
    private static readonly DcRigModule Chorus = Module("chorus", ("rateHz", 0.8f), ("depthMs", 8f), ("mix", 0.3f));

    [Fact]
    public void A_chain_with_a_known_eq_and_one_overdrive_returns_that_curve_and_that_drive_stage()
    {
        var summary = ToneSoundSummarizer.Summarize(new DcRigPreset([Overdrive, PeakAt1K, Chorus]), new KnownChainRenderer());

        Assert.NotNull(summary);
        var curve = summary.EqCurve;
        Assert.InRange(curve.First().Hz, ToneSoundSummarizer.CurveMinHz, 60);
        Assert.InRange(curve.Last().Hz, 12_000, ToneSoundSummarizer.CurveMaxHz);
        var peak = curve.MaxBy(p => p.Db)!;
        Assert.InRange(peak.Hz, 800, 1250);
        Assert.InRange(peak.Db, 7.5, 9.5);
        // Away from the peak the curve is flat; the lowest bands span a single FFT bin, so they read a little noise.
        Assert.All(curve.Where(p => p.Hz is < 150 or > 6000), p => Assert.InRange(p.Db, -1.5, 1.5));

        var drive = Assert.Single(summary.Drive);
        Assert.Equal((0, "overdrive"), (drive.Index, drive.ModuleTypeId));
        Assert.True(drive.HarmonicsPercent > 10, $"the overdrive made {drive.HarmonicsPercent} % harmonics");
        Assert.Same(drive, summary.MainDrive);
        Assert.True(summary.GainDb > 3, $"the driven chain's gain read {summary.GainDb} dB");

        var chorus = Assert.Single(summary.Modulation);
        Assert.Equal((2, "chorus", 0.5, 0.3, 0.8), (chorus.Index, chorus.ModuleTypeId, chorus.Depth, chorus.Mix, chorus.RateHz));
        Assert.Empty(summary.Echo);
    }

    [Fact]
    public void A_clean_chain_has_no_drive_stage_and_a_flat_chain_a_flat_curve()
    {
        var clean = ToneSoundSummarizer.Summarize(new DcRigPreset([PeakAt1K, Module("gain", ("gainDb", 6f))]), new KnownChainRenderer());
        var flat = ToneSoundSummarizer.Summarize(new DcRigPreset([Module("gain", ("gainDb", -4f))]), new KnownChainRenderer());

        Assert.NotNull(clean);
        Assert.Empty(clean.Drive);
        Assert.Null(clean.MainDrive);
        Assert.True(clean.HarmonicsPercent < 1, $"a linear chain made {clean.HarmonicsPercent} % harmonics");
        Assert.NotNull(flat);
        Assert.All(flat.EqCurve, p => Assert.InRange(p.Db, -0.2, 0.2));
        Assert.InRange(flat.GainDb, -4.2, -3.8);
    }

    [Fact]
    public void A_renderer_that_refuses_gives_no_summary() =>
        Assert.Null(ToneSoundSummarizer.Summarize(new DcRigPreset([Overdrive]), new KnownChainRenderer { Refuse = true }));

    /// <summary>
    ///     Units with a closed form: <c>overdrive</c> a hard tanh, <c>eq</c> its mid band as an RBJ peaking filter,
    ///     <c>gain</c> a plain gain; anything else passes through. Renders the left channel and copies it right.
    /// </summary>
    internal sealed class KnownChainRenderer : IOfflineToneRenderer
    {
        public bool Refuse { get; init; }

        public bool TryRender(DcRigPreset rig, float[] left, float[] right, int sampleRate)
        {
            if (Refuse) return false;
            foreach (var m in rig.Modules)
            {
                switch (m.ModuleTypeId)
                {
                    case "overdrive":
                    {
                        var k = 1 + 40 * m.Params["drive"];
                        for (var i = 0; i < left.Length; i++) left[i] = 0.5f * MathF.Tanh(k * left[i]);
                        break;
                    }
                    case "eq":
                        Peaking(left, sampleRate, m.Params["midFreq"], m.Params["midGainDb"], m.Params["midQ"]);
                        break;
                    case "gain":
                    {
                        var g = MathF.Pow(10, m.Params["gainDb"] / 20);
                        for (var i = 0; i < left.Length; i++) left[i] *= g;
                        break;
                    }
                }
            }

            left.CopyTo(right, 0);
            return true;
        }

        private static void Peaking(float[] x, int rate, double hz, double gainDb, double q)
        {
            var a = Math.Pow(10, gainDb / 40);
            var w = 2 * Math.PI * hz / rate;
            var alpha = Math.Sin(w) / (2 * q);
            var a0 = 1 + alpha / a;
            double b0 = (1 + alpha * a) / a0, b1 = -2 * Math.Cos(w) / a0, b2 = (1 - alpha * a) / a0;
            double a1 = -2 * Math.Cos(w) / a0, a2 = (1 - alpha / a) / a0;
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (var i = 0; i < x.Length; i++)
            {
                var y = b0 * x[i] + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
                (x2, x1, y2, y1) = (x1, x[i], y1, y);
                x[i] = (float)y;
            }
        }
    }
}
