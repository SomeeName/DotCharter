using DotCharter.Services.Audio.StemSeparation.Cache;
using DotCharter.Services.Export.Audio;
using DotCharter.Services.Import.Audio;
using DotCharter.Tests.Services.Import.Audio;
using DotCharter.Tone.Infrastructure.Storage;
using JuceSharp;

namespace DotCharter.Tests.Services.Export.Audio;

/// <summary>
///     Encoder delay on the main load path: the same click track as FLAC, Opus,
///     MP3, Vorbis and AAC must put every click where the WAV puts it, within 1 ms, through
///     the decoder the editor plays the song with. The engine drops an MP3's LAME delay
///     (#1503); Opus and AAC are formats the engine cannot read, so their main path is
///     ffmpeg (which honours the Opus pre-skip and the MP4 edit list). The fixtures are
///     encoded at test time; the cases skip without an ffmpeg that has the encoder.
/// </summary>
public sealed class EncoderDelayMainPathTests : IDisposable
{
    private const int Rate = 44100;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DotCharterTests", "encoder-delay-" + Guid.NewGuid().ToString("N"));

    public static TheoryData<string> EditorFormats => ["WAV", "FLAC", "Vorbis", "MP3 CBR", "MP3 VBR"];

    [Theory]
    [MemberData(nameof(EditorFormats))]
    public void A_song_the_engine_reads_plays_every_click_where_the_wav_has_it(string name)
    {
        var format = ClickTrack.All.Single(f => f.Name == name);
        var file = ClickTrack.Write(_dir, Rate, format, PcmDecoderFixture.Ffmpeg());

        var editor = ClickTrack.EditorDecode(file);

        Assert.NotNull(editor);
        ClickTrack.AssertAt(ClickTrack.Expected(Rate), ClickTrack.Measure(editor), $"{name} in the editor");
    }

    /// <summary>
    ///     MPEG-1 (32 to 48 kHz) and MPEG-2 (22.05 kHz) frames differ in length, so the info frame the
    ///     engine drops does too: 1,729 and 1,153 samples. The export loader decodes the same way.
    /// </summary>
    [Theory]
    [InlineData("MP3 CBR", 22050)]
    [InlineData("MP3 CBR", 32000)]
    [InlineData("MP3 VBR", 48000)]
    public void An_mp3_at_any_rate_plays_and_exports_where_the_wav_has_it(string name, int rate)
    {
        var format = ClickTrack.All.Single(f => f.Name == name);
        var ffmpeg = PcmDecoderFixture.Ffmpeg();
        var file = ClickTrack.Write(_dir, rate, format, ffmpeg);

        var editor = ClickTrack.EditorDecode(file);
        var exported = PcmAudioLoader.Load(file, [], ClickTrack.EditorDecode, ffmpeg);

        Assert.NotNull(editor);
        // The padding comes off the end too. Windows Media reports a VBR file a few ms short of its
        // real length (its own estimate, older than #1503), so that one is only never longer.
        var frames = ClickTrack.Build(rate).Samples.Length / 2;
        if (format == ClickTrack.Mp3Cbr) Assert.Equal(frames, editor.FrameCount);
        else Assert.InRange(editor.FrameCount, frames - rate / 50, frames);
        ClickTrack.AssertAt(ClickTrack.Expected(rate), ClickTrack.Measure(editor), $"{name} at {rate} Hz in the editor");
        ClickTrack.AssertAt(ClickTrack.Expected(rate), ClickTrack.Measure(exported), $"{name} at {rate} Hz through the export loader");
    }

    /// <summary>The waveform the editor draws comes from the same native reader as playback.</summary>
    [Theory]
    [InlineData("WAV")]
    [InlineData("MP3 CBR")]
    public void The_waveform_draws_the_first_click_where_the_wav_has_it(string name)
    {
        var format = ClickTrack.All.Single(f => f.Name == name);
        var file = ClickTrack.Write(_dir, Rate, format, PcmDecoderFixture.Ffmpeg());

        var peaks = JuceAudioEngine.GenerateWaveform(file, 1.0);

        var first = Array.FindIndex(peaks, p => p > 0.3f);
        Assert.True(Math.Abs(first - ClickTrack.FirstClickSeconds * 1000) <= 1,
            $"{name}: the waveform's first click is at {first} ms, the WAV has it at {ClickTrack.FirstClickSeconds * 1000} ms");
    }

    /// <summary>The engine and the app's own parse agree on what is dropped, which is what an old chart moves by.</summary>
    [Theory]
    [InlineData("MP3 CBR", 44100, 1729)]
    [InlineData("MP3 VBR", 44100, 1729)]
    [InlineData("MP3 CBR", 22050, 1153)]
    public void The_app_reads_the_same_priming_the_engine_drops(string name, int rate, int frames)
    {
        var format = ClickTrack.All.Single(f => f.Name == name);
        var file = ClickTrack.Write(_dir, rate, format, PcmDecoderFixture.Ffmpeg());

        var priming = Mp3Priming.Read(file);

        Assert.NotNull(priming);
        Assert.Equal(frames, priming.SkipFrames);
        Assert.Equal(ClickTrack.Build(rate).Samples.Length / 2, priming.LengthFrames);
    }

    /// <summary>
    ///     An iTunes MP3 says where its audio starts in an <c>iTunSMPB</c> comment instead of a LAME
    ///     tag. Built here from a tagless LAME encode (576 samples of priming, 1,105 with the
    ///     decoder's) with the comment an iTunes encode of it would carry.
    /// </summary>
    [Fact]
    public void An_mp3_with_an_itunes_gapless_comment_plays_where_the_wav_has_it()
    {
        var ffmpeg = PcmDecoderFixture.Ffmpeg("libmp3lame");
        var wav = ClickTrack.Write(_dir, Rate, ClickTrack.Wav, ffmpeg);
        var bare = Path.Combine(_dir, "bare.mp3");
        ClickTrack.Run(ffmpeg, ["-hide_banner", "-loglevel", "error", "-y", "-i", wav, "-c:a", "libmp3lame", "-b:a", "192k",
            "-write_xing", "0", "-id3v2_version", "0", bare]);
        var frames = ClickTrack.Build(Rate).Samples.Length / 2;
        var file = Path.Combine(_dir, "itunes.mp3");
        File.WriteAllBytes(file, [.. Mp3TagFixture.ItunSmpbTag(1105, 0, frames), .. File.ReadAllBytes(bare)]);

        var editor = ClickTrack.EditorDecode(file);

        Assert.NotNull(editor);
        Assert.Equal(1105 - 528, Mp3Priming.Read(file)?.SkipFrames);
        Assert.Equal(frames, editor.FrameCount);
        ClickTrack.AssertAt(ClickTrack.Expected(Rate), ClickTrack.Measure(editor), "the iTunes MP3 in the editor");
    }

    [Fact]
    public void An_opus_file_loads_without_its_pre_skip()
    {
        var ffmpeg = PcmDecoderFixture.Ffmpeg();
        var file = ClickTrack.Write(_dir, Rate, ClickTrack.Opus, ffmpeg);

        var loaded = PcmAudioLoader.Load(file, [], ClickTrack.EditorDecode, ffmpeg);

        ClickTrack.AssertAt(ClickTrack.Expected(Rate), ClickTrack.Measure(loaded), "Opus through the loader");
    }

    /// <summary>
    ///     An Opus song (a <c>.dcsong</c> package, a library song) opens as the WAV ffmpeg decodes it
    ///     to at 48 kHz; that WAV is what plays and what the waveform reads.
    /// </summary>
    [Fact]
    public async Task An_opus_song_opens_as_a_wav_without_its_pre_skip()
    {
        var ffmpeg = PcmDecoderFixture.Ffmpeg();
        var file = ClickTrack.Write(_dir, Rate, ClickTrack.Opus, ffmpeg);
        var wav = Path.Combine(_dir, "song-from-opus.wav");

        await new FfmpegStemEncoder(ffmpegResolver: () => ffmpeg).DecodeToWavAsync(file, StemCodec.Opus, wav, TestContext.Current.CancellationToken);

        var editor = ClickTrack.EditorDecode(wav);
        Assert.NotNull(editor);
        Assert.Equal(48000, editor.SampleRate);
        ClickTrack.AssertAt(ClickTrack.Expected(editor.SampleRate), ClickTrack.Measure(editor), "the Opus song in the editor");
    }

    /// <summary>
    ///     AAC (<c>.m4a</c>): the engine has no reader for it, so the editor cannot play it and every
    ///     derived path hands it to ffmpeg, which honours the MP4 edit list.
    /// </summary>
    [Fact]
    public void An_aac_file_is_decoded_by_ffmpeg_without_its_priming()
    {
        var ffmpeg = PcmDecoderFixture.Ffmpeg();
        var file = ClickTrack.Write(_dir, Rate, ClickTrack.Aac, ffmpeg);

        var loaded = PcmAudioLoader.Load(file, [], ClickTrack.EditorDecode, ffmpeg);
        using var input = EditorTimedInput.For(file, ClickTrack.EditorDecode);

        Assert.Null(ClickTrack.EditorDecode(file));
        Assert.False(input.IsEditorDecode);
        ClickTrack.AssertAt(ClickTrack.Expected(Rate), ClickTrack.Measure(loaded), "AAC through the loader");
    }

    /// <summary>
    ///     ffmpeg alone drops an MP3's priming, and so does the engine now: a file it re-encoded from
    ///     the editor's decode (an added silence, a companion song, a packaged stem) lands where
    ///     the editor plays the MP3.
    /// </summary>
    [Fact]
    public void An_mp3_reencoded_through_the_editor_decode_keeps_the_editors_timing()
    {
        var ffmpeg = PcmDecoderFixture.Ffmpeg();
        var file = ClickTrack.Write(_dir, Rate, ClickTrack.Mp3Cbr, ffmpeg);
        var output = Path.Combine(_dir, "reencoded.wav");

        using (var input = EditorTimedInput.For(file, ClickTrack.EditorDecode))
        {
            Assert.True(input.IsEditorDecode);
            ClickTrack.Run(ffmpeg, ["-hide_banner", "-loglevel", "error", "-y", "-i", input.Path, "-c:a", "pcm_s16le", output]);
        }

        ClickTrack.AssertAt(ClickTrack.Expected(Rate), ClickTrack.Measure(ClickTrack.EditorDecode(output)!), "the re-encoded MP3");
    }

    [Fact]
    public void A_lossless_file_or_one_the_engine_cannot_read_goes_to_ffmpeg_as_it_is()
    {
        using var flac = EditorTimedInput.For("song.flac", _ => throw new InvalidOperationException("a lossless file is never decoded"));
        using var opus = EditorTimedInput.For("song.opus", _ => null);

        Assert.Equal("song.flac", flac.Path);
        Assert.False(flac.IsEditorDecode);
        Assert.Equal("song.opus", opus.Path);
        Assert.False(opus.IsEditorDecode);
    }

    public void Dispose() => BestEffortDelete.Directory(_dir);
}
