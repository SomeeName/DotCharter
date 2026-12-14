using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Tests.Audio.Dsp.Spectrum;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tests.Presentation.Dialogs;

/// <summary>
///     The Tone designer's sound card (#1603): a tone is measured offline and its rows filled, only the newest request
///     lands, no tone clears the card, and with no offline rig the card says so instead of drawing a curve.
/// </summary>
public sealed class ToneSoundSummaryCardViewModelTests
{
    private static RsTone Tone(string key) => RsToneAuthoring.CreateDefaultTone(key, key, RsGearCatalog.Shared);

    [Fact]
    public async Task A_tone_is_measured_and_its_rows_filled()
    {
        var card = new ToneSoundSummaryCardViewModel(FakeLocalization.English(), new ToneSoundSummarizerTests.KnownChainRenderer(), TimeSpan.Zero);

        card.Show(Tone("clean"));
        await card.Pending;

        Assert.True(card.IsReady);
        Assert.False(card.HasStatus);
        Assert.True(card.EqCurveDb.Count > 20);
        Assert.EndsWith("dB", card.GainText, StringComparison.Ordinal);
        Assert.Equal("Clean", card.DriveText);
        Assert.False(string.IsNullOrEmpty(card.ModulationText));

        card.Show(null);
        Assert.False(card.IsReady);
        Assert.Empty(card.EqCurveDb);
    }

    [Fact]
    public async Task Only_the_newest_request_lands()
    {
        var renderer = new CountingRenderer();
        var card = new ToneSoundSummaryCardViewModel(FakeLocalization.English(), renderer, TimeSpan.FromMilliseconds(50));

        card.Show(Tone("a"));
        var first = card.Pending;
        card.Show(Tone("b"));
        await Task.WhenAll(first, card.Pending);

        Assert.True(card.IsReady);
        Assert.Equal(1, renderer.Summaries);
    }

    [Fact]
    public void Without_an_offline_rig_the_card_says_so()
    {
        var card = new ToneSoundSummaryCardViewModel(FakeLocalization.English(), null, TimeSpan.Zero);

        card.Show(Tone("clean"));

        Assert.False(card.IsReady);
        Assert.True(card.HasStatus);
        Assert.Contains("offline", card.StatusText, StringComparison.Ordinal);
    }

    /// <summary>Counts whole summaries by their drain: each starts with one empty-rig render, which comes back silent.</summary>
    private sealed class CountingRenderer : DotCharter.Tone.Audio.Dsp.Spectrum.IOfflineToneRenderer
    {
        private readonly ToneSoundSummarizerTests.KnownChainRenderer _units = new();

        public int Summaries { get; private set; }

        public bool TryRender(DotCharter.Tone.Audio.Dsp.RsToneConversion.DcRigPreset rig, float[] left, float[] right, int sampleRate)
        {
            if (rig.Modules.Count == 0) Summaries++;
            return _units.TryRender(rig, left, right, sampleRate);
        }
    }
}
