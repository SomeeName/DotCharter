using DotCharter.Services.Audio.StemSeparation.Cache;
using DotCharter.Services.Export;
using DotCharter.Services.Export.Audio;
using DotCharter.Services.Import.Audio;
using DotCharter.Services.Package.DcSong;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Services.Export.Audio;

/// <summary>
///     Encoder delay on the slower audio paths: the Rocksmith audio, the stem cache,
///     the <c>.dcsong</c> package, an added silence and the companion song. Each one must put
///     every click of the click track where the editor plays it, which is where the WAV has it
///     for every format, MP3 included since the engine drops its encoder delay (#1503).
///     Release lane: every case encodes and decodes
///     a 52 s file several times with the real ffmpeg.
/// </summary>
public sealed class EncoderDelayPathTests : IDisposable
{
    private const int Rate = 44100;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DotCharterTests", "encoder-paths-" + Guid.NewGuid().ToString("N"));

    public static TheoryData<string> Formats => [.. ClickTrack.All.Select(f => f.Name)];

    [Theory]
    [MemberData(nameof(Formats))]
    public void The_rocksmith_audio_keeps_the_editors_timing(string name)
    {
        var (_, file, ffmpeg) = Source(name);

        var pcm = PcmAudioLoader.Load(file, [], ClickTrack.EditorDecode, ffmpeg);
        var wem = Path.Combine(_dir, "song.wem");
        WemWriter.WriteFile(wem, WemCodec.Vorbis, pcm.Samples, pcm.Channels, pcm.SampleRate);
        var decoded = JuceSharp.JuceWemDecoder.DecodeFile(wem, out var info);

        ClickTrack.AssertAt(ClickTrack.Expected(Rate), ClickTrack.Measure(decoded, info.Channels, info.SampleRate), $"{name} as .wem");
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task A_cached_opus_stem_keeps_the_editors_timing(string name)
    {
        var (_, file, ffmpeg) = Source(name);
        var encoder = new FfmpegStemEncoder(ffmpegResolver: () => ffmpeg);
        var wav = Path.Combine(_dir, "stem.wav");
        PcmAudioLoader.WriteWav(wav, PcmAudioLoader.Load(file, [], ClickTrack.EditorDecode, ffmpeg));

        var opus = await encoder.EncodeAsync(wav, Path.Combine(_dir, "stem-cache"), StemCodec.Opus, TestContext.Current.CancellationToken);
        var back = await encoder.DecodeToWavAsync(opus, StemCodec.Opus, Path.Combine(_dir, "stem-back.wav"), TestContext.Current.CancellationToken);

        ClickTrack.AssertAt(ClickTrack.Expected(Rate), ClickTrack.Measure(ClickTrack.EditorDecode(back)!), $"{name} through the stem cache");
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task A_dcsong_keeps_the_song_and_its_stems_where_the_editor_plays_them(string name)
    {
        var (_, file, ffmpeg) = Source(name);
        var encoder = new FfmpegStemEncoder(ffmpegResolver: () => ffmpeg);
        var expected = ClickTrack.Expected(Rate);

        foreach (var lossless in new[] { false, true })
        {
            var output = Path.Combine(_dir, lossless ? "flac.dcsong" : "opus.dcsong");
            await new DcSongWriter(encoder, configuredFfmpegPath: () => ffmpeg).WriteAsync(new DcSongWriteRequest
            {
                Project = new ChartProject(), AudioPath = file, OutputPath = output, Lossless = lossless,
                Stems = [new DcSongStemSource("drums", file)]
            }, cancellationToken: TestContext.Current.CancellationToken);

            using var package = DcSongPackage.Open(output);
            var codec = package.Manifest.Find(DcSongFileRole.Audio)!.Path.EndsWith(".flac", StringComparison.Ordinal) ? StemCodec.Flac : StemCodec.Opus;
            var song = await Unpack(package.OpenAudio(), codec, encoder, "song" + lossless);
            var stem = await Unpack(package.OpenStem("drums"), StemCodec.Opus, encoder, "drums" + lossless);

            ClickTrack.AssertAt(expected, song, $"{name} as the song of a {(lossless ? "FLAC" : "Opus")} .dcsong");
            ClickTrack.AssertAt(expected, stem, $"{name} as a stem of a .dcsong");
        }
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task Added_silence_moves_the_song_and_its_stems_by_exactly_the_silence(string name)
    {
        var (_, file, ffmpeg) = Source(name);
        var project = Directory.CreateDirectory(Path.Combine(_dir, "project")).FullName;
        var splicer = new AudioSilenceSplicer(null, null, null, resolveFfmpeg: () => ffmpeg);

        var result = await splicer.SpliceAsync(new SilenceSpliceRequest(file, [new SilenceSpliceFile("drums", file)], project, 1.0, 0),
            TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded, result.Failure.ToString());
        var (first, last) = ClickTrack.Expected(Rate);
        ClickTrack.AssertAt((first + 1, last + 1), ClickTrack.Measure(ClickTrack.EditorDecode(result.AudioPath!)!), $"{name} after Add silence");
        ClickTrack.AssertAt((first + 1, last + 1), ClickTrack.Measure(ClickTrack.EditorDecode(result.Stems[0].Path)!), $"{name} stem after Add silence");
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void The_import_silence_bake_moves_the_song_by_exactly_the_silence(string name)
    {
        var (_, file, ffmpeg) = Source(name);
        var project = Directory.CreateDirectory(Path.Combine(_dir, "import")).FullName;

        var result = ImportAudioPreparer.Prepare(file, project, 1.0, 0, resolveFfmpeg: () => ffmpeg);

        Assert.True(result.SilenceBaked);
        var (first, last) = ClickTrack.Expected(Rate);
        var baked = ClickTrack.EditorDecode(Path.Combine(project, result.WorkingAudioFileName))!;
        ClickTrack.AssertAt((first + 1, last + 1), ClickTrack.Measure(baked), $"{name} after the import silence bake");
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void The_companion_song_keeps_the_editors_timing(string name)
    {
        var (_, file, ffmpeg) = Source(name);
        var project = Directory.CreateDirectory(Path.Combine(_dir, "companion")).FullName;
        var snapshot = new ChartProject { AudioFileName = Path.GetFileName(file) };

        var (audio, _) = new ExportCompanionMedia(new FakeAppLogger()).Ensure(Path.Combine(project, "song.dcproj"), snapshot,
            audioLengthMs: null, new AppConfig { FfmpegPath = ffmpeg }, workingAudio: file, outputDirectory: Path.Combine(project, "export"));

        Assert.NotNull(audio);
        ClickTrack.AssertAt(ClickTrack.Expected(Rate), ClickTrack.Measure(ClickTrack.EditorDecode(audio)!), $"{name} as the companion song.ogg");
    }

    private (ClickFormat Format, string File, string Ffmpeg) Source(string name)
    {
        var format = ClickTrack.All.Single(f => f.Name == name);
        var ffmpeg = PcmDecoderFixture.Ffmpeg();
        PcmDecoderFixture.RequireEncoder(ffmpeg, "libopus");
        return (format, ClickTrack.Write(Path.Combine(_dir, "source"), Rate, format, ffmpeg), ffmpeg);
    }

    private async Task<(double First, double Last)> Unpack(Stream stream, StemCodec codec, FfmpegStemEncoder encoder, string name)
    {
        var encoded = Path.Combine(_dir, name + (codec == StemCodec.Flac ? ".flac" : ".opus"));
        await using (stream)
        await using (var file = File.Create(encoded))
            await stream.CopyToAsync(file, TestContext.Current.CancellationToken);
        var wav = await encoder.DecodeToWavAsync(encoded, codec, Path.Combine(_dir, name + ".wav"), TestContext.Current.CancellationToken);
        return ClickTrack.Measure(ClickTrack.EditorDecode(wav)!);
    }

    public void Dispose() => BestEffortDelete.Directory(_dir);
}
