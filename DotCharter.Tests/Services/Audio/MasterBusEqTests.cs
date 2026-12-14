using DotCharter.Tone.Audio.Equalizer;
using JuceSharp;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     The master bus EQ lifted out of <c>JuceAudioPlaybackService</c>. Its
///     <see cref="MasterBusEq.Section" /> is what the engine rebuild replays, so a section
///     applied while there is NO engine must still be kept; and with no engine every read
///     answers "nothing to ask" instead of throwing.
/// </summary>
public sealed class MasterBusEqTests
{
    [Fact]
    public void ASectionAppliedWithoutAnEngine_IsKeptForTheNextEngine()
    {
        var eq = new MasterBusEq(null);
        var section = new EqSection();

        eq.Apply(section, engine: null);

        Assert.Same(section, eq.Section);
    }

    [Fact]
    public void TheLatestSection_Wins()
    {
        var eq = new MasterBusEq(null);
        eq.Apply(new EqSection(), engine: null);
        var latest = new EqSection();

        eq.Apply(latest, engine: null);

        Assert.Same(latest, eq.Section);
    }

    [Fact]
    public void WithNoEngine_TheActiveCountIsMinusOne_EvenAfterASection()
    {
        var eq = new MasterBusEq(null);
        Assert.Equal(-1, eq.ActiveCount(null));

        eq.Apply(new EqSection(), engine: null);

        Assert.Equal(-1, eq.ActiveCount(null));
    }

    [Theory]
    [InlineData(JuceAudioEngine.MinEqSpectrumBins - 1)]
    [InlineData(JuceAudioEngine.MinEqSpectrumBins)]
    [InlineData(JuceAudioEngine.MaxEqSpectrumBins + 1)]
    public void ASpectrumRead_WithNoEngineOrABadSize_WritesNothing(int bins) =>
        Assert.Equal(0, new MasterBusEq(null).ReadSpectrum(null, new float[bins]));

    [Fact]
    public void ANullSection_IsRefused()
    {
        var eq = new MasterBusEq(null);

        Assert.Throws<ArgumentNullException>(() => eq.Apply(null!, engine: null));
        Assert.Null(eq.Section);
    }
}
