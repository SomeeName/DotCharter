using DotCharter.Mcp;
using DotCharter.Presentation.Shared;
using DotCharter.Tone.Audio.ChartSynth;
using DotCharter.Tone.Audio.Equalizer;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     The MCP's door to the Mixer tab (#1294): each set_ call goes through the tab's own view-model setters, so it reaches
///     the audio service and the saved config exactly as a click does, and a choice the tab would refuse is refused with
///     its reason and changes nothing. Test fakes only, no audio device.
/// </summary>
public sealed class MixerMcpBridgeTests
{
    private sealed class Rig
    {
        public Rig(bool twoSeats = true, bool eq = true)
        {
            Audio = new FakeChartSynthAudio { TwoSeats = twoSeats, SupportsParametricEq = eq };
            Transport = new TransportViewModel(Audio, new ProjectState(), Config, FakeLocalization.KeysOnly());
            Transport.ChartSynthInstrument.LoadInfoForTest();
            Stems = new StemMixerViewModel(new ProjectState(), StemAudio, FakeLocalization.KeysOnly());
            Stems.Tracks.Clear();
            var master = new StemTrackViewModel(StemAudio, "Original", muted: true, FakeLocalization.KeysOnly());
            Drums = new StemTrackViewModel(StemAudio, new Stem { Name = "drums", Path = "drums.wav" }, FakeLocalization.KeysOnly());
            foreach (var track in (StemTrackViewModel[])[master, Drums])
            {
                track.AttachOwner(Stems);
                Stems.Tracks.Add(track);
            }

            Bridge = new MixerMcpBridge(() => Transport, () => Stems);
        }

        public FakeChartSynthAudio Audio { get; }
        public FakeAudioPlaybackService StemAudio { get; } = new();
        public FakeConfigurationService Config { get; } = new();
        public TransportViewModel Transport { get; }
        public StemMixerViewModel Stems { get; }
        public StemTrackViewModel Drums { get; }
        public MixerMcpBridge Bridge { get; }
    }

    [Fact]
    public void Routing_drives_the_service_and_the_config_as_the_card_does()
    {
        var r = new Rig();
        Assert.Null(r.Bridge.SetSoundRouting(ChartSoundSource.OwnRig, ChartSoundSeatRoute.GuitarAndBass));

        Assert.Equal(ChartSoundSource.OwnRig, r.Transport.SoundRouting.Source);
        Assert.False(r.Audio.ChartSynthPlaysSongTones);
        Assert.Equal(ChartSoundSeatRoute.GuitarAndBass, r.Audio.ChartSeatRoute);
        Assert.Equal(ChartSoundSeatRoute.GuitarAndBass, r.Config.LoadAppConfig().ChartSoundSeatRoute);
        var read = r.Bridge.Read().Routing;
        Assert.Equal((ChartSoundSource.OwnRig, ChartSoundSeatRoute.GuitarAndBass), (read.Source, read.SeatRoute));
    }

    [Fact]
    public void Routing_the_card_cannot_honour_is_refused_with_its_reason()
    {
        var r = new Rig(twoSeats: false);
        var routeWrites = r.Audio.SeatRouteWrites.Count; // the transport's start-up restore writes the saved route once
        Assert.Contains("no VST instrument", r.Bridge.SetSoundRouting(ChartSoundSource.MyInstrument, null), StringComparison.Ordinal);
        Assert.Contains("one live input", r.Bridge.SetSoundRouting(null, ChartSoundSeatRoute.BassOnly), StringComparison.Ordinal);
        Assert.Equal(ChartSoundSource.SongTones, r.Transport.SoundRouting.Source);
        Assert.Equal(routeWrites, r.Audio.SeatRouteWrites.Count);
        Assert.Contains("one live input", r.Bridge.Read().Routing.SeatRouteUnavailable, StringComparison.Ordinal);
    }

    [Fact]
    public void Instrument_goes_through_the_pickers_to_the_service()
    {
        var r = new Rig();
        Assert.Null(r.Bridge.SetInstrument(bass: true, ChartSynthModel.PjBass, ChartSynthPickup.Bridge, null));
        Assert.Null(r.Bridge.SetInstrument(bass: false, ChartSynthModel.LesPaul, null, coilSplit: true));

        Assert.Equal(new ChartSynthInstrument(ChartSynthModel.PjBass, ChartSynthPickup.Bridge, false), r.Audio.BassInstrument);
        Assert.Equal(ChartSynthModel.LesPaul, r.Audio.GuitarInstrument.Model);
        Assert.True(r.Audio.GuitarInstrument.CoilSplit);
        Assert.Equal(ChartSynthModel.PjBass, r.Bridge.Read().Bass!.Model);
    }

    [Fact]
    public void Instrument_the_pickers_do_not_offer_is_refused()
    {
        var r = new Rig();
        var writes = r.Audio.InstrumentWrites.Count;
        Assert.Contains("not a bass model", r.Bridge.SetInstrument(bass: true, ChartSynthModel.LesPaul, null, null), StringComparison.Ordinal);
        Assert.Contains("only the guitar", r.Bridge.SetInstrument(bass: true, null, null, coilSplit: true), StringComparison.Ordinal);
        Assert.Contains("no humbucker", r.Bridge.SetInstrument(bass: false, ChartSynthModel.Telecaster, null, coilSplit: true), StringComparison.Ordinal);
        Assert.Contains("no Neck pickup", r.Bridge.SetInstrument(bass: true, ChartSynthModel.PrecisionBass, ChartSynthPickup.Neck, null), StringComparison.Ordinal);
        Assert.Equal(writes, r.Audio.InstrumentWrites.Count); // a refused field leaves the model as it was
    }

    [Fact]
    public void Eq_goes_through_the_module_to_the_engine()
    {
        var r = new Rig();
        Assert.Null(r.Bridge.SetEq(new McpEqChange(Route: EqRoute.Both, TrimDb: -2, Band: 3, Type: EqBandType.Bell, FrequencyHz: 1000, GainDb: 4, Q: 2)));

        var pushed = r.Audio.LastEqSection!;
        Assert.Equal(EqRoute.Both, pushed.Route);
        Assert.Equal(-2, pushed.TrimDb, 3);
        var band = pushed.Bands[2];
        Assert.Equal((EqBandType.Bell, 4.0), (band.Type, band.GainDb));
        Assert.Equal(1000, band.FrequencyHz, 0);
        Assert.Equal(2, band.Q, 2);
        Assert.Equal(2, r.Transport.Eq.SelectedIndex);
        Assert.Equal(4, r.Bridge.Read().Eq.Bands[2].GainDb);
    }

    [Fact]
    public void Eq_outside_the_modules_ranges_is_refused_and_changes_nothing()
    {
        var r = new Rig();
        var before = r.Bridge.Read().Eq;
        Assert.Contains("band is 1 to 6", r.Bridge.SetEq(new McpEqChange(Band: 7, GainDb: 1)), StringComparison.Ordinal);
        Assert.Contains("needs band", r.Bridge.SetEq(new McpEqChange(GainDb: 1)), StringComparison.Ordinal);
        Assert.Contains("gainDb", r.Bridge.SetEq(new McpEqChange(Band: 1, GainDb: 40)), StringComparison.Ordinal);
        Assert.Contains("no EQ preset", r.Bridge.SetEq(new McpEqChange(Preset: "nope")), StringComparison.Ordinal);
        Assert.Equal(before.Bands, r.Bridge.Read().Eq.Bands);
        var noEngine = new Rig(eq: false);
        Assert.Contains("no parametric EQ", noEngine.Bridge.SetEq(new McpEqChange(Enabled: false)), StringComparison.Ordinal);
        Assert.Null(noEngine.Audio.LastEqSection);
    }

    [Fact]
    public void Stem_strips_take_level_mute_and_solo_with_their_own_rules()
    {
        var r = new Rig();
        Assert.Null(r.Bridge.SetStem("Drums", -6, null, null));
        Assert.Equal(Math.Pow(10, -6 / 20.0), r.StemAudio.StemVolumes["drums"], 6);
        Assert.Equal(-6, r.Bridge.Read().Stems.Single(s => s.Name == "drums").LevelDb, 2);

        Assert.Null(r.Bridge.SetStem("original", null, muted: false, null));
        Assert.True(r.Drums.IsMuted); // the strips' cross-track rule: the original mix and the stems never play together

        Assert.Contains("no stem named", r.Bridge.SetStem("vocals", 0, null, null), StringComparison.Ordinal);
        Assert.Contains("not a number", r.Bridge.SetStem("drums", double.NaN, null, null), StringComparison.Ordinal);
        Assert.Contains("no solo", r.Bridge.SetStem("original", null, null, solo: true), StringComparison.Ordinal);
    }

    /// <summary>#1678: MCP takes the range the fader shows, so a level it sets is one the strip can display.</summary>
    [Fact]
    public void Stem_level_over_MCP_is_held_to_the_faders_range()
    {
        var r = new Rig();
        Assert.Null(r.Bridge.SetStem("drums", 12, null, null));
        Assert.Equal(LevelScale.MaximumDb, r.Bridge.Read().Stems.Single(s => s.Name == "drums").LevelDb, 2);
        Assert.Equal(Math.Pow(10, LevelScale.MaximumDb / 20), r.StemAudio.StemVolumes["drums"], 6);

        Assert.Null(r.Bridge.SetStem("drums", -96, null, null));
        Assert.Equal(0, r.StemAudio.StemVolumes["drums"]);
        Assert.Equal(LevelScale.MinimumDb, r.Bridge.Read().Stems.Single(s => s.Name == "drums").LevelDb, 2);
    }
}
