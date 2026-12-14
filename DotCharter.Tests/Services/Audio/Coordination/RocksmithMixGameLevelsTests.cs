using DotCharter.Services.Ai.Match;
using DotCharter.Services.Audio.Coordination;
using DotCharter.Tests.Audio.Dsp.RsToneConversion.Fidelity;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tests.Services.Audio.Coordination;

/// <summary>
///     The Rocksmith mix against levels MEASURED IN THE GAME (September 2022 build,
///     recorded from the game's master output; #1801, #1808). The fixture below is the
///     game's numbers, frozen: nothing in it is computed by the code under test.
///     <list type="bullet">
///         <item>Own rig: the game's default bass tone, converted and levelled the way the
///         mix does it, rendered offline on the Null device with a 110 Hz sine at
///         -20 dBFS RMS (the input the game was measured with), only its Volume changed.</item>
///         <item>Song: pink noise through the mix's song gain and its master limiter. The
///         engine's limiter cannot render offline, so <see cref="MasterLimiterModel" />
///         repeats its per-sample loop (<c>MasterLimiter.h</c>) with the mix's settings.</item>
///         <item>Both: the song and the own rig summed through that limiter, against the
///         power sum of the game's two measured paths (they share one master).</item>
///     </list>
/// </summary>
[Collection("NativeEngine")]
public sealed class RocksmithMixGameLevelsTests
{
    private const int Rate = 48_000;
    private const double ToleranceDb = 0.5;

    /// <summary>The game's output RMS (dBFS) per tone Volume for the 110 Hz sine at
    /// -20 dBFS RMS (owner's notes, "Tone volume"). -36 and below, 0 and above sit on the
    /// game's ceiling.</summary>
    private static readonly Dictionary<float, double> GameToneRmsDb = new()
    {
        [-0.5f] = -34.4, [-1f] = -33.9, [-3f] = -31.9, [-6f] = -28.9, [-12f] = -22.9, [-18f] = -16.9,
        [-24f] = -10.9, [-30f] = -5.4, [-36f] = -4.7, [-48f] = -4.7, [0f] = -4.7, [3f] = -4.7
    };

    /// <summary>The game's song output against the file (dB) at Music 100, below its ceiling:
    /// plain gain, bank - 2 (owner's notes, "Song volume").</summary>
    private static readonly Dictionary<double, double> GameSongGainDb = new()
    {
        [-12.0] = -14.0, [-6.0] = -8.0, [0.0] = -2.0, [6.0] = 4.0
    };

    /// <summary>Pink noise at -8 dBFS RMS with bank +6: only 3.4 dB louder than at bank 0,
    /// peaks held at about -0.4 dBFS (owner's notes, "ceiling").</summary>
    private const double GameIntoCeilingOverBank0Db = 3.4;

    private const double GameSongPeakDbfs = -0.4;

    /// <summary>The game's default bass tone; only its Volume is changed per case.</summary>
    private const string DefaultBassTone =
        """{"Key": "VolTone", "Name": "VolTone", "Volume": "{V}", "GearList": {"PrePedal1": {"Type": "Pedals", "Key": "Bass_Pedal_EdenWTDI", "KnobValues": {"Bass_Pedal_EdenWTDI_Gain": 18, "Bass_Pedal_EdenWTDI_Bass": 3, "Bass_Pedal_EdenWTDI_Mid": 4, "Bass_Pedal_EdenWTDI_Treble": 3, "Bass_Pedal_EdenWTDI_Enhance": 1, "Bass_Pedal_EdenWTDI_LoShift": 1, "Bass_Pedal_EdenWTDI_MidShift": 0, "Bass_Pedal_EdenWTDI_Compression": 0}}, "Amp": {"Type": "Amps", "Key": "Bass_Amp_EdenWT550", "KnobValues": {"Bass_Amp_EdenWT550_Gain": 14, "Bass_Amp_EdenWT550_Bass": 2, "Bass_Amp_EdenWT550_Lo": -4, "Bass_Amp_EdenWT550_LoFreq": 300, "Bass_Amp_EdenWT550_Mid": 4, "Bass_Amp_EdenWT550_MidFreq": 1200, "Bass_Amp_EdenWT550_Hi": -2, "Bass_Amp_EdenWT550_HiFreq": 2.6, "Bass_Amp_EdenWT550_Treble": 8, "Bass_Amp_EdenWT550_Enhance": 49}}, "PostPedal1": {"Type": "Pedals", "Key": "Bass_Pedal_MBComp", "KnobValues": {"Bass_Pedal_MBComp_Compress": 28, "Bass_Pedal_MBComp_Rate": 97, "Bass_Pedal_MBComp_Filter": 450}}, "Cabinet": {"Type": "Cabinets", "Key": "Bass_Cab_EdenD610XST_Condenser_Edge", "KnobValues": {}}, "Rack1": {"Type": "Racks", "Key": "Rack_StudioCompressor", "KnobValues": {"Rack_StudioCompressor_Threshold": -12.5, "Rack_StudioCompressor_Ratio": 3, "Rack_StudioCompressor_Attack": 30, "Rack_StudioCompressor_Release": 90}}}}""";

    [Fact]
    public async Task OwnRig_SongAndBoth_PlayWithinHalfADbOfTheGame()
    {
        using var host = new NullDeviceRigHost();
        NativeRequirement.SkipWhenUnavailable(!host.IsAvailable, host.Describe());
        var levelling = new RsToneLevelling(new RenderedToneLoudnessMeter(host)) { InGameVolumes = true };
        var sine = Sine(110.0, -20.0, 7.0);
        var misses = new List<string>();
        var rig = new Dictionary<float, float[]>();
        foreach (var (volume, game) in GameToneRmsDb)
        {
            var preset = await LevelledAsync(levelling, volume);
            rig[volume] = Render(host, preset, sine);
            Check(misses, $"own rig, Volume {volume}", RmsDb(Steady(rig[volume])), game);
        }

        foreach (var (bank, gain) in GameSongGainDb)
        {
            foreach (var level in new[] { -20.0, -8.0 })
            {
                if (bank == 6.0 && level == -8.0) continue;
                var pink = Pink(level, 8.0);
                var played = MasterLimiterModel.Run(Scaled(pink, RocksmithMix.SongGainDb(bank, 100)));
                Check(misses, $"song, bank {bank}, pink {level}", RmsDb(Steady(played)), RmsDb(Steady(pink)) + gain);
            }
        }

        var loud = Pink(-8.0, 8.0);
        var limited = MasterLimiterModel.Run(Scaled(loud, RocksmithMix.SongGainDb(6.0, 100)));
        Check(misses, "song, bank +6 into the ceiling",
            RmsDb(Steady(limited)), RmsDb(Steady(loud)) + GameSongGainDb[0.0] + GameIntoCeilingOverBank0Db);
        Assert.True(PeakDb(limited) <= GameSongPeakDbfs + 0.01, $"song peak {PeakDb(limited):F2} dBFS over the game's {GameSongPeakDbfs}");

        foreach (var (bank, volume) in new[] { (0.0, -12f), (-6.0, -12f), (0.0, -24f) })
        {
            var pink = Pink(-20.0, 7.0);
            var song = Scaled(pink, RocksmithMix.SongGainDb(bank, 100));
            var both = MasterLimiterModel.Run(song.Zip(rig[volume], (s, g) => s + g).ToArray());
            var gameSum = 10.0 * Math.Log10(Math.Pow(10.0, (RmsDb(Steady(pink)) + GameSongGainDb[bank]) / 10.0) +
                                            Math.Pow(10.0, GameToneRmsDb[volume] / 10.0));
            Check(misses, $"both, bank {bank}, Volume {volume}", RmsDb(Steady(both)), gameSum);
        }

        Assert.True(misses.Count == 0, "more than 0.5 dB off the game:\n" + string.Join("\n", misses));
    }

    private static void Check(List<string> misses, string what, double actual, double game)
    {
        var line = $"{what}: {actual:F2} dB, game {game:F2} dB, off by {actual - game:+0.00;-0.00}";
        TestContext.Current.TestOutputHelper?.WriteLine(line);
        if (Math.Abs(actual - game) > ToleranceDb) misses.Add(line);
    }

    private static async Task<DcRigPreset> LevelledAsync(RsToneLevelling levelling, float volume)
    {
        var json = DefaultBassTone.Replace("{V}", volume.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.True(RsToneJsonParser.TryParse(json, out var tone));
        var converted = new Dictionary<string, DcRigPreset>(StringComparer.OrdinalIgnoreCase)
        {
            ["t"] = new RsToneConverter().ConvertFilled(tone!, out _)
        };
        var volumes = new Dictionary<string, float> { ["t"] = tone!.VolumeDb };
        levelling.Level(converted, volumes, out var pending);
        await levelling.MeasureAsync(pending, TestContext.Current.CancellationToken);
        return levelling.Level(converted, volumes, out _)["t"];
    }

    /// <summary>The rig's mono output for <paramref name="input" /> (left channel; the
    /// rig is mono-in, the right channel is the same).</summary>
    private static float[] Render(IOfflineRigHost host, DcRigPreset preset, float[] input)
    {
        const int preRoll = 12_000;
        var l = new float[preRoll + input.Length];
        input.CopyTo(l, preRoll);
        var r = (float[])l.Clone();
        host.Render(preset, l, r, Rate);
        return l[preRoll..];
    }

    private static float[] Sine(double hz, double rmsDb, double seconds)
    {
        var amp = Math.Pow(10.0, rmsDb / 20.0) * Math.Sqrt(2.0);
        return Enumerable.Range(0, (int)(seconds * Rate)).Select(i => (float)(amp * Math.Sin(2 * Math.PI * hz * i / Rate))).ToArray();
    }

    /// <summary>Seeded pink noise built the way the game's test file was: Gaussian white
    /// noise shaped by 1/sqrt(f) down to the lowest bin, at <paramref name="rmsDb" />, clipped
    /// to full scale.</summary>
    private static float[] Pink(double rmsDb, double seconds)
    {
        const int n = 1 << 19;
        var rng = new Random(1808);
        var re = new double[n];
        var im = new double[n];
        for (var i = 0; i < n; i++)
            re[i] = Math.Sqrt(-2.0 * Math.Log(1.0 - rng.NextDouble())) * Math.Cos(2.0 * Math.PI * rng.NextDouble());
        ToneMetrics.Fft(re, im);
        for (var k = 1; k < n; k++)
        {
            var scale = 1.0 / Math.Sqrt(Math.Min(k, n - k));
            re[k] *= scale;
            im[k] *= -scale; // conjugated: a forward transform of the conjugate is the inverse
        }

        im[0] = -im[0];
        ToneMetrics.Fft(re, im);
        var x = re.Take((int)(seconds * Rate)).ToArray();
        var gain = Math.Pow(10.0, rmsDb / 20.0) / Math.Sqrt(x.Average(v => v * v));
        return x.Select(v => (float)Math.Clamp(v * gain, -1.0, 1.0)).ToArray();
    }

    private static float[] Scaled(float[] x, double gainDb)
    {
        var g = (float)Math.Pow(10.0, gainDb / 20.0);
        return x.Select(v => v * g).ToArray();
    }

    /// <summary>The steady part: from 2 s on, past the rig's compressors settling and the
    /// limiter's first grab.</summary>
    private static float[] Steady(float[] x) => x[(2 * Rate)..];

    private static double RmsDb(float[] x) => 10.0 * Math.Log10(x.Average(v => (double)v * v) + 1e-30);

    private static double PeakDb(float[] x) => 20.0 * Math.Log10(x.Max(MathF.Abs) + 1e-30);

    /// <summary>
    ///     The engine's master limiter, sample for sample (<c>MasterLimiter.h</c>): a 1 ms
    ///     look-ahead, the sliding minimum of the per-sample targets taken from the 4x TRUE
    ///     peak (<c>dcdsp_truepeak.h</c>, which reports a sample's peak 8 samples after it,
    ///     #1813), released by a one-pole at 1/(release·rate), held as a sliding minimum over
    ///     L-6 frames and box-averaged over L-7, then the delayed sample times the gain,
    ///     clamped to the ceiling. Run at the Rocksmith mix's settings
    ///     (<see cref="RocksmithMix.Limiter" />).
    /// </summary>
    private static class MasterLimiterModel
    {
        private const int HalfTaps = 8;
        private const int Taps = 2 * HalfTaps;

        public static float[] Run(float[] x)
        {
            var setting = RocksmithMix.Limiter;
            var ceiling = (float)Math.Pow(10.0, setting.CeilingDb / 20.0);
            const int look = Rate / 1000;
            var run = Math.Max(1, look - HalfTaps + 1);
            var release = Math.Min(1f, 1f / Math.Max(1f, setting.ReleaseMs * Rate * 0.001f));
            var peaks = TruePeaks(x);
            var released = new float[x.Length];
            var r = 1f;
            for (var i = 0; i < x.Length; i++)
            {
                var peak = i >= HalfTaps ? peaks[i - HalfTaps] : 0f;
                var target = peak > ceiling ? ceiling / peak : 1f;
                r = target < r ? target : r + (target - r) * release;
                if (target >= 1f && r > 0.9995f) r = 1f;
                released[i] = r;
            }

            var held = new float[x.Length];
            for (var i = 0; i < x.Length; i++)
            {
                var min = 1f;
                for (var k = Math.Max(0, i - run); k <= i; k++) min = Math.Min(min, released[k]);
                held[i] = min;
            }

            var y = new float[x.Length];
            for (var i = 0; i < x.Length; i++)
            {
                var sum = 0.0;
                var below = false;
                for (var k = i - run + 1; k <= i; k++)
                {
                    var h = k >= 0 ? held[k] : 1f;
                    sum += h;
                    below |= h < 1f;
                }

                var gain = below ? (float)(sum / run) : 1f;
                var delayed = i >= look ? x[i - look] : 0f;
                y[i] = Math.Clamp(delayed * gain, -ceiling, ceiling);
            }

            return y;
        }

        /// <summary>Each sample's true peak up to the next sample: the sample and three
        /// Kaiser-windowed sinc points between (16 taps, beta 6), the loudest refined with a
        /// parabola through its neighbours, as <c>TruePeakDetector</c> computes it.</summary>
        private static float[] TruePeaks(float[] x)
        {
            var coef = Coefficients();
            float At(long i) => i >= 0 && i < x.Length ? x[i] : 0f;
            var peaks = new float[x.Length];
            var prevLast = 0f;
            var g = new float[6];
            for (var a = 0; a < x.Length; a++)
            {
                g[0] = prevLast;
                g[1] = x[a];
                for (var p = 0; p < 3; p++)
                {
                    var acc = 0f;
                    for (var i = 0; i < Taps; i++) acc += coef[p, i] * At(a - HalfTaps + 1 + i);
                    g[2 + p] = acc;
                }

                g[5] = At(a + 1);
                prevLast = g[4];
                var best = 1;
                for (var j = 2; j <= 4; j++)
                {
                    if (Math.Abs(g[j]) > Math.Abs(g[best])) best = j;
                }

                peaks[a] = Refine(g[best - 1], g[best], g[best + 1]);
            }

            return peaks;
        }

        private static float Refine(float y0, float y1, float y2)
        {
            if (y1 < 0f) (y0, y1, y2) = (-y0, -y1, -y2);
            if (!(y1 >= y0 && y1 >= y2)) return y1;
            var d = y0 - 2f * y1 + y2;
            if (!(d < 0f)) return y1;
            var crest = y1 - (y0 - y2) * (y0 - y2) / (8f * d);
            return float.IsFinite(crest) ? crest : y1;
        }

        private static float[,] Coefficients()
        {
            var c = new float[3, Taps];
            for (var p = 1; p <= 3; p++)
            {
                var raw = new double[Taps];
                for (var i = 0; i < Taps; i++)
                {
                    var u = HalfTaps - 1 - i + p / 4.0;
                    var r = u / HalfTaps;
                    raw[i] = Math.Sin(Math.PI * u) / (Math.PI * u) * BesselI0(6.0 * Math.Sqrt(Math.Max(0.0, 1.0 - r * r)));
                }

                var sum = raw.Sum();
                for (var i = 0; i < Taps; i++) c[p - 1, i] = (float)(raw[i] / sum);
            }

            return c;
        }

        private static double BesselI0(double x)
        {
            var term = 1.0;
            var sum = 1.0;
            for (var k = 1; k < 40; k++)
            {
                term *= x * x / 4.0 / ((double)k * k);
                sum += term;
            }

            return sum;
        }
    }
}
