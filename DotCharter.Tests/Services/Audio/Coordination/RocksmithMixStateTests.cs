using DotCharter.Presentation.Screens.Editor;
using DotCharter.Services.Audio.Coordination;
using DotCharter.Tone.Audio.Abstractions;

namespace DotCharter.Tests.Services.Audio.Coordination;

/// <summary>
///     The Rocksmith mix REPLACES the editor mix and gives it back unchanged: the
///     transport's levels and mutes, the stem mixer's levels, mutes and solos, and the
///     user's own limiter. The song gain follows the Volume (dB) the export writes.
/// </summary>
public sealed class RocksmithMixStateTests
{
    private readonly FakeAudioPlaybackService _audio = new();
    private readonly FakeConfigurationService _config = new();
    private readonly ProjectState _state = new() { ActiveProject = new ChartProject { Chart = new ChartData { AudioVolume = -8.0 } } };

    private RocksmithMixState Mix() => new(_config, _state, _audio);

    private static readonly TransportMix User = new(0.7, false, 1.3, true, false, 0.4, false, true, 0.9, false, false);

    private (double, double, double, double) Engine() =>
        (_audio.Volume, _audio.SongVolume, _audio.InputVolume, _audio.VstInstrumentVolume);

    [Fact]
    public void WhileOn_TheGameBalanceReplacesTheEditorMix_AndOffRestoresItExactly()
    {
        var mix = Mix();
        var stage = new TransportGainStage(_audio, mix);
        stage.Apply(User, hasInstrumentVst: false);
        var before = Engine();

        mix.SetOn(true);
        stage.Apply(User, hasInstrumentVst: false);
        Assert.Equal((1.0, Math.Pow(10, -10.0 / 20), 1.0, 1.0), Engine());

        mix.SetOn(false);
        stage.Apply(User, hasInstrumentVst: false);
        Assert.Equal(before, Engine());
        Assert.Equal(User, stage.Resolve(User));
    }

    [Fact]
    public void ChangingTheSongsVolume_MovesTheSongGain1To1()
    {
        var mix = Mix();
        var before = mix.SongGainDb;

        _state.ActiveProject!.Chart.AudioVolume = -5.0;

        Assert.Equal(-10.0, before, 9);
        Assert.Equal(before + 3.0, mix.SongGainDb, 9);
    }

    [Fact]
    public void ThePreview_UsesItsOwnBankVolume()
    {
        _state.ActiveProject!.Chart.PreviewVolume = -7.0;

        Assert.Equal(-9.0, Mix().PreviewGainDb, 9);
    }

    [Fact]
    public void TheSliders_ScaleSongAndToneLinearly_AndArePersisted()
    {
        var mix = Mix();
        mix.SetOn(true);
        mix.SetMusic(50);
        mix.SetInstrument(80);

        var played = mix.Resolve(User);

        Assert.Equal(Math.Pow(10, -10.0 / 20) * 0.5, played.EffectiveSong, 9);
        Assert.Equal(0.8, played.EffectiveInput, 9);
        Assert.Equal(0.8, played.EffectiveChartSound, 9);
        Assert.Equal((true, 50, 80), (_config.AppConfig.RocksmithMixEnabled, _config.AppConfig.RocksmithMixMusic,
            _config.AppConfig.RocksmithMixInstrument));
    }

    [Fact]
    public void ToneFromTheGame_PassesThroughUntouched()
    {
        var mix = Mix();
        mix.SetOn(true);
        mix.SetInstrument(60);
        mix.IsToneFromGame = () => true;

        Assert.Equal(1.0, mix.Resolve(User).EffectiveInput, 9);
    }

    [Fact]
    public void TheLimiter_IsAnOverrideAtMinusHalfADb_ClearedWhenOff()
    {
        var mix = Mix();

        mix.SetOn(true);
        Assert.Equal(RocksmithMix.Limiter, _audio.LimiterOverride!.Value);
        Assert.Empty(_audio.LimiterPushes);

        mix.SetOn(false);
        Assert.Null(_audio.LimiterOverride);
    }

    [Fact]
    public void ASavedSwitch_ComesBackOn()
    {
        _config.AppConfig.RocksmithMixEnabled = true;

        Assert.True(Mix().IsOn);
        Assert.NotNull(_audio.LimiterOverride);
    }

    [Fact]
    public void WhileOn_AMutedOrSoloedStemChangesNothing()
    {
        var mix = Mix();
        var stems = new RecordingStems("drums", "bass");
        var gate = new RocksmithMixStemGate(stems, mix);
        mix.SetOn(true);
        var held = stems.Snapshot();

        gate.SetStemMute("drums", false);
        gate.SetStemSolo("bass", true);
        gate.SetStemVolume("bass", 2.0);
        gate.SetMasterMixMuted(true);

        Assert.Equal(held, stems.Snapshot());
        Assert.All(stems.Stems.Values, s => Assert.True(s.Muted && !s.Soloed));
        Assert.False(stems.MasterMuted);
    }

    [Fact]
    public void TurningItOff_BringsTheStemMutesAndSolosBackUnchanged()
    {
        var mix = Mix();
        var stems = new RecordingStems("drums", "bass", "vocals");
        var gate = new RocksmithMixStemGate(stems, mix);
        gate.SetStemMute("drums", true);
        gate.SetStemSolo("bass", true);
        gate.SetStemVolume("vocals", 0.25);
        gate.SetMasterMixMuted(true);
        var user = stems.Snapshot();

        mix.SetOn(true);
        Assert.NotEqual(user, stems.Snapshot());
        mix.SetOn(false);

        Assert.Equal(user, stems.Snapshot());
    }

    [Fact]
    public void TheClipWarning_LightsWhenTheLimiterWorks_AndHoldsForTwoSeconds()
    {
        var mix = Mix();
        var now = 0L;
        var vm = new RocksmithMixViewModel(mix, FakeLocalization.English(), clockMs: () => now);
        _audio.MasterLimiterReductionDb = 3f;

        vm.Poll();
        Assert.False(vm.IsLimiting); // off: nothing to warn about

        vm.IsOn = true;
        vm.Poll();
        Assert.True(vm.IsLimiting);
        Assert.NotNull(vm.MixerTip);

        _audio.MasterLimiterReductionDb = 0f;
        now = RocksmithMixViewModel.HoldMs - 1;
        vm.Poll();
        Assert.True(vm.IsLimiting);
        now = RocksmithMixViewModel.HoldMs + 1;
        vm.Poll();
        Assert.False(vm.IsLimiting);
    }

    private sealed class RecordingStems(params string[] names) : IStemMixer
    {
        public Dictionary<string, (double Volume, bool Muted, bool Soloed)> Stems { get; } =
            names.ToDictionary(n => n, _ => (1.0, false, false));

        public bool MasterMuted { get; private set; }

        public double SongVolume { get; set; } = 1.0;

        public bool HasStems => Stems.Count > 0;

        public IReadOnlyList<string> LoadedStemNames => [.. Stems.Keys];

        public string Snapshot() => $"{MasterMuted}|{SongVolume}|" + string.Join(";", Stems.Select(s => $"{s.Key}={s.Value}"));

        public Task LoadStemsAsync(IReadOnlyList<StemLoadRequest> stems) => Task.CompletedTask;

        public void ClearStems() => Stems.Clear();

        public void SetStemVolume(string name, double linearGain) => Stems[name] = Stems[name] with { Volume = linearGain };

        public void SetStemMute(string name, bool muted) => Stems[name] = Stems[name] with { Muted = muted };

        public void SetStemSolo(string name, bool soloed) => Stems[name] = Stems[name] with { Soloed = soloed };

        public void SetMasterMixMuted(bool muted) => MasterMuted = muted;
    }
}
