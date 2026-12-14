using DotCharter.Services.Import.Audio;

namespace DotCharter.Tests.Services.Import.Audio;

/// <summary>
///     The app's copy of the engine's MP3 encoder-delay parse (#1503) on synthetic headers. The
///     real-encoder agreement with the engine is in <c>EncoderDelayMainPathTests</c>.
/// </summary>
public sealed class Mp3PrimingTests
{
    [Fact]
    public void A_lame_tag_drops_the_info_frame_the_delay_and_one_sample()
    {
        var priming = Read(Mp3TagFixture.LameInfoFrame(576, 960, 2000));

        Assert.NotNull(priming);
        Assert.Equal(1152 + 576 + 1, priming.SkipFrames);
        Assert.Equal(2000L * 1152 - 576 - 960, priming.LengthFrames);
        Assert.Equal(44100, priming.SampleRate);
        Assert.Equal(1729 * 1000.0 / 44100, priming.SkipMs, 9);
    }

    [Fact]
    public void An_id3_tag_before_the_frame_is_skipped()
    {
        var priming = Read([.. Mp3TagFixture.ItunSmpbTag(0, 0, 0), .. Mp3TagFixture.LameInfoFrame(576, 0, 10)]);

        Assert.Equal(1729, priming?.SkipFrames);
    }

    /// <summary>iTunSMPB counts the decoder's 529 samples, of which Windows Media already drops 528.</summary>
    [Fact]
    public void An_itunes_comment_without_an_info_frame_gives_the_delay_less_the_decoder_delay()
    {
        var priming = Read([.. Mp3TagFixture.ItunSmpbTag(1105, 300, 123456), .. Mp3TagFixture.PlainFrame()]);

        Assert.NotNull(priming);
        Assert.Equal(1105 - 528, priming.SkipFrames);
        Assert.Equal(123456, priming.LengthFrames);
    }

    [Fact]
    public void A_file_that_does_not_say_where_its_audio_starts_drops_nothing()
    {
        Assert.Null(Read(Mp3TagFixture.PlainFrame()));
        Assert.Null(Read("RIFF\0\0\0\0WAVEfmt "u8.ToArray()));
        Assert.Null(Read([]));
    }

    private static Mp3PrimingInfo? Read(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return Mp3Priming.Read(stream);
    }
}
