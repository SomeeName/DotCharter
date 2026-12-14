using DotCharter.Services.Export.Audio;
using JuceSharp.AudioIo;

namespace DotCharter.Tests.Services.Export.Audio;

/// <summary>One lossy or lossless way of storing the click track: a name, the file extension and the ffmpeg encoder.</summary>
public sealed record ClickFormat(string Name, string Extension, string Encoder, string[] CodecArgs)
{
    public override string ToString() => Name;
}

/// <summary>
///     A synthetic click track for the encoder-delay checks: 100 sharp 3 ms bursts
///     every 500 ms, encoded to every format the app reads and measured to the sample.
///     A codec's priming shows up as every click landing late by the same amount.
/// </summary>
internal static class ClickTrack
{
    public const int Clicks = 100;

    /// <summary>The worst offset a path may have against the WAV, in seconds.</summary>
    public const double ToleranceSeconds = 0.001;

    public static readonly ClickFormat Wav = new("WAV", ".wav", "pcm_s16le", []);
    public static readonly ClickFormat Flac = new("FLAC", ".flac", "flac", ["-c:a", "flac"]);
    public static readonly ClickFormat Opus = new("Opus", ".opus", "libopus", ["-c:a", "libopus", "-b:a", "192k"]);
    public static readonly ClickFormat Mp3Cbr = new("MP3 CBR", ".mp3", "libmp3lame", ["-c:a", "libmp3lame", "-b:a", "192k"]);
    public static readonly ClickFormat Mp3Vbr = new("MP3 VBR", ".vbr.mp3", "libmp3lame", ["-c:a", "libmp3lame", "-q:a", "2"]);
    public static readonly ClickFormat Vorbis = new("Vorbis", ".ogg", "libvorbis", ["-c:a", "libvorbis", "-q:a", "5"]);

    /// <summary>AAC in an MP4 (iTunes, YouTube): the engine cannot read it, so ffmpeg decodes it on every path.</summary>
    public static readonly ClickFormat Aac = new("AAC", ".m4a", "aac", ["-c:a", "aac", "-b:a", "192k"]);

    public static IEnumerable<ClickFormat> All => [Wav, Flac, Opus, Mp3Cbr, Mp3Vbr, Vorbis, Aac];

    /// <summary>Where the first click sits in the WAV, in seconds.</summary>
    public static double FirstClickSeconds => 0.5;

    /// <summary>16-bit stereo: half a second of silence, then the clicks, then 1.5 s of tail.</summary>
    public static PcmAudio Build(int rate)
    {
        var frames = rate / 2 * (Clicks + 1) + rate * 3 / 2;
        var samples = new short[frames * 2];
        for (var k = 0; k < Clicks; k++)
        {
            var start = rate / 2 * (k + 1);
            for (var i = 0; i < rate * 3 / 1000; i++)
            {
                var v = (short)(Math.Sin(2 * Math.PI * 2000 * i / rate) * 22000);
                samples[(start + i) * 2] = v;
                samples[(start + i) * 2 + 1] = v;
            }
        }

        return new PcmAudio(samples, 2, rate);
    }

    /// <summary>The click track in <paramref name="format" />, encoded by <paramref name="ffmpeg" /> from the WAV.</summary>
    public static string Write(string dir, int rate, ClickFormat format, string ffmpeg)
    {
        Directory.CreateDirectory(dir);
        var wav = Path.Combine(dir, $"click{rate}.wav");
        if (!File.Exists(wav)) PcmAudioLoader.WriteWav(wav, Build(rate));
        if (format == Wav) return wav;

        PcmDecoderFixture.RequireEncoder(ffmpeg, format.Encoder);
        var output = Path.Combine(dir, $"click{rate}{format.Extension}");
        Run(ffmpeg, ["-hide_banner", "-loglevel", "error", "-y", "-i", wav, .. format.CodecArgs, output]);
        return output;
    }

    /// <summary>The first and the last click of a decode, in seconds from its start.</summary>
    public static (double First, double Last) Measure(float[] interleaved, int channels, int rate)
    {
        var onsets = new List<int>();
        var frames = interleaved.Length / channels;
        var frame = 0;
        while (frame < frames)
        {
            if (Math.Abs(interleaved[frame * channels]) > 0.3f)
            {
                onsets.Add(frame);
                frame += rate / 4;
            }
            else
            {
                frame++;
            }
        }

        Assert.True(onsets.Count == Clicks, $"found {onsets.Count} clicks in the decode, expected {Clicks}");
        return (onsets[0] / (double)rate, onsets[^1] / (double)rate);
    }

    public static (double First, double Last) Measure(AudioBuffer buffer) =>
        Measure(buffer.Interleaved, buffer.Channels, buffer.SampleRate);

    public static (double First, double Last) Measure(PcmAudio pcm) =>
        Measure(Array.ConvertAll(pcm.Samples, s => s / 32768f), pcm.Channels, pcm.SampleRate);

    /// <summary>
    ///     Where the WAV's clicks are. Every format must decode there: the engine drops an
    ///     MP3's encoder delay since #1503 (it used to play a LAME file 1,729 samples late).
    /// </summary>
    public static (double First, double Last) Expected(int rate)
    {
        var first = Math.Round(FirstClickSeconds * rate) / rate;
        return (first, first + (Clicks - 1) * 0.5);
    }

    /// <summary>Fails with the offset in ms when either click is more than 1 ms from <paramref name="expected" />.</summary>
    public static void AssertAt((double First, double Last) expected, (double First, double Last) actual, string path)
    {
        var first = (actual.First - expected.First) * 1000;
        var last = (actual.Last - expected.Last) * 1000;
        Assert.True(Math.Abs(first) <= ToleranceSeconds * 1000 && Math.Abs(last) <= ToleranceSeconds * 1000,
            $"{path}: the first click is {first:+0.00;-0.00} ms and the last {last:+0.00;-0.00} ms off");
    }

    /// <summary>The editor's decoder, or null for a format it cannot read (as the product's own wrapper does).</summary>
    public static AudioBuffer? EditorDecode(string path)
    {
        try
        {
            return JuceAudioDecoder.Decode(path);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    public static void Run(string ffmpeg, string[] args)
    {
        var info = new System.Diagnostics.ProcessStartInfo(ffmpeg) { CreateNoWindow = true, UseShellExecute = false };
        foreach (var a in args) info.ArgumentList.Add(a);
        // A deadlock detector, never a budget.
        var run = BoundedProcess.Run(info, TimeSpan.FromMinutes(2), "ffmpeg (click track)");
        Assert.True(run.ExitCode == 0, $"ffmpeg exited {run.ExitCode}: {run.StandardError}");
    }
}
