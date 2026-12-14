using JuceSharp.Dsp;

namespace DotCharter.Services.Audio.Dsp.Tones;

/// <summary>
///     How driven a tone sounds, 0 clean to 1 heavily driven, read from what the tone did to the clip that went in.
///     <para>
///         EQ, an amp's tone stack and a cabinet only colour what is already there: every frequency that comes out went
///         in, so the take follows the dry clip bin by bin (their coherence is 1). Gain stages that clip make new
///         harmonics and intermodulation the dry clip does not have. So the dry clip and the take are cut into
///         <see cref="FrameSize" />-sample frames, the coherence of each frequency between them is read over all frames,
///         and the share of the take's power from 60 Hz to 8 kHz that does NOT follow the dry clip is the measure. A share
///         of <see cref="FullShare" /> or more reads 1. The take may trail the dry clip by the game's latency: the lag is
///         found first (the phase-only cross-correlation) and taken out.
///     </para>
///     <para>
///         Measured on two takes from the real game (the stock riff, <c>ToneDriveMeterTests</c>): the quiet passage the
///         game played before it switched to the requested tone reads a share of about 0.02, the project's clean tone
///         about 0.1 and the driven one about 0.3, on the same bars of the riff. A hard clipper on synthetic plucks reads
///         about 0.3 too. The frame-by-frame drive the stem checks use (crest factor and spectral flatness) read exactly
///         0.5 on all of them, because real guitar, even the dry input, sits past both ends of its scale.
///     </para>
///     <para>
///         Limits: reverb or delay tails longer than a frame and modulation (chorus, flanger) also lower the coherence, so
///         a wet clean tone reads somewhat driven.
///     </para>
/// </summary>
public static class ToneDriveMeter
{
    /// <summary>The frame, in samples (about 85 ms at 48 kHz).</summary>
    public const int FrameSize = 4096;

    /// <summary>The share of the take that does not follow the dry clip that reads as fully driven.</summary>
    public const double FullShare = 0.35;

    private const int Hop = FrameSize / 4;
    private const double FromHz = 60;
    private const double ToHz = 8000;

    // The take may trail the dry clip by up to this much (the game's own block latency).
    private const double MaxLagMs = 100;

    private const int MinFrames = 8;

    /// <summary>
    ///     The drive of <paramref name="wet" /> (the take) against <paramref name="dry" /> (the clip that went in, starting at
    ///     the same time), or null when the clip is too short or silent to tell.
    /// </summary>
    public static double? Measure(ReadOnlySpan<float> dry, ReadOnlySpan<float> wet, int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        var spectra = new Spectra(sampleRate);
        if (!spectra.Read(dry, wet, 0)) return null;
        var lag = spectra.Lag((int)(MaxLagMs / 1000 * sampleRate));
        if (lag > 0 && !spectra.Read(dry, wet, lag)) return null;
        if (spectra.NonCoherentShare() is not { } share) return null;
        return Math.Round(Math.Clamp(share / FullShare, 0, 1), 3);
    }

    // The averaged auto and cross spectra of one dry clip and its take.
    private sealed class Spectra
    {
        private readonly JuceFft _fft = new(FrameSize);
        private readonly float[] _window = new float[FrameSize];
        private readonly float[] _re = new float[FrameSize];
        private readonly float[] _im = new float[FrameSize];
        private readonly double[] _dry = new double[FrameSize / 2 + 1];
        private readonly double[] _wet = new double[FrameSize / 2 + 1];
        private readonly double[] _crossRe = new double[FrameSize / 2 + 1];
        private readonly double[] _crossIm = new double[FrameSize / 2 + 1];
        private readonly float[] _dryRe = new float[FrameSize];
        private readonly float[] _dryIm = new float[FrameSize];
        private readonly double _binHz;

        public Spectra(int sampleRate)
        {
            _binHz = (double)sampleRate / FrameSize;
            for (var i = 0; i < FrameSize; i++) _window[i] = 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * i / (FrameSize - 1));
        }

        // Reads every frame of the dry clip and of the take lag samples later; false when there are too few.
        public bool Read(ReadOnlySpan<float> dry, ReadOnlySpan<float> wet, int lag)
        {
            Array.Clear(_dry);
            Array.Clear(_wet);
            Array.Clear(_crossRe);
            Array.Clear(_crossIm);
            var length = Math.Min(dry.Length, wet.Length - lag);
            var frames = 0;
            for (var start = 0; start + FrameSize <= length; start += Hop, frames++)
            {
                Transform(dry.Slice(start, FrameSize), _dryRe, _dryIm);
                Transform(wet.Slice(start + lag, FrameSize), _re, _im);
                for (var k = 0; k < _dry.Length; k++)
                {
                    _dry[k] += (double)_dryRe[k] * _dryRe[k] + (double)_dryIm[k] * _dryIm[k];
                    _wet[k] += (double)_re[k] * _re[k] + (double)_im[k] * _im[k];
                    // conj(dry) * wet
                    _crossRe[k] += (double)_dryRe[k] * _re[k] + (double)_dryIm[k] * _im[k];
                    _crossIm[k] += (double)_dryRe[k] * _im[k] - (double)_dryIm[k] * _re[k];
                }
            }

            return frames >= MinFrames;
        }

        // The lag (0 to maxLag samples) where the phase-only cross-correlation of the two peaks.
        public int Lag(int maxLag)
        {
            // The inverse transform of the whitened cross spectrum, as the conjugate of a forward one.
            for (var k = 0; k < FrameSize; k++)
            {
                var b = k <= FrameSize / 2 ? k : FrameSize - k;
                var magnitude = Math.Sqrt(_crossRe[b] * _crossRe[b] + _crossIm[b] * _crossIm[b]);
                var sign = k <= FrameSize / 2 ? 1 : -1;
                _re[k] = magnitude > 0 ? (float)(_crossRe[b] / magnitude) : 0f;
                _im[k] = magnitude > 0 ? (float)(-sign * _crossIm[b] / magnitude) : 0f;
            }

            _fft.Forward(_re, _im);
            var (best, lag) = (float.NegativeInfinity, 0);
            for (var t = 0; t <= Math.Min(maxLag, FrameSize / 2); t++)
            {
                if (_re[t] <= best) continue;
                (best, lag) = (_re[t], t);
            }

            return lag;
        }

        // The share of the take's power in the band that the dry clip does not explain; null when the take is silent there.
        public double? NonCoherentShare()
        {
            double total = 0, coherent = 0;
            for (var k = 1; k < _wet.Length; k++)
            {
                var hz = k * _binHz;
                if (hz is < FromHz or > ToHz) continue;
                total += _wet[k];
                var auto = _dry[k] * _wet[k];
                if (auto <= 0) continue;
                coherent += (_crossRe[k] * _crossRe[k] + _crossIm[k] * _crossIm[k]) / _dry[k];
            }

            return total > 0 ? 1 - coherent / total : null;
        }

        private void Transform(ReadOnlySpan<float> frame, float[] re, float[] im)
        {
            for (var i = 0; i < FrameSize; i++) re[i] = float.IsFinite(frame[i]) ? frame[i] * _window[i] : 0f;
            Array.Clear(im);
            _fft.Forward(re, im);
        }
    }
}
