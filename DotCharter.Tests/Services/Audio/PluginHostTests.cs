using DotCharter.Tone.Audio.Engine;
using DotCharter.Tone.Audio.Midi;
using DotCharter.Tone.Audio.Vst;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     The plug-in host (#1755): the instrument queue before an engine exists, the VST gate an engine swap holds,
///     and what a rebuild carries over. Driven without an engine, so no plug-in is ever loaded.
/// </summary>
public sealed class PluginHostTests : IDisposable
{
    private readonly FakeAppLogger _logger = new();
    private readonly PluginHost _plugins;

    public PluginHostTests()
    {
        var host = new AudioEngineHost(_logger, null, FakeLocalization.KeysOnly());
        var preview = new ChartMidiPreview(() => host.Current, () => false, () => false);
        var route = new ChartMidiRoute(preview, () => host.Current, () => _plugins!.HoldsMidiRoute, () => false, _logger);
        _plugins = new PluginHost(host, route, () => false, _logger, null, FakeLocalization.KeysOnly());
    }

    public void Dispose() => _plugins.DisposeSandbox();

    [Fact]
    public void An_instrument_requested_before_the_engine_is_queued_and_already_holds_the_midi_route()
    {
        var reported = new List<bool>();
        _plugins.InstrumentVstLoadChanged += (_, loaded) => reported.Add(loaded);

        _plugins.LoadInstrumentVst(@"C:\plugins\Instrument.vst3");

        // WinMM must not open in the gap before the engine drains the queue.
        Assert.True(_plugins.HoldsMidiRoute);
        Assert.True(_plugins.IsInstrumentVstLoading);
        Assert.False(_plugins.IsInstrumentVstLoaded);
        Assert.Equal([false], reported);
    }

    [Fact]
    public void An_engine_swap_runs_while_holding_the_vst_gate_and_gives_it_back()
    {
        var heldDuringSwap = -1;

        _plugins.RunEngineSwap(() => heldDuringSwap = _plugins.VstGate.CurrentCount);

        Assert.Equal(0, heldDuringSwap);
        Assert.Equal(1, _plugins.VstGate.CurrentCount);
    }

    [Fact]
    public void Without_an_engine_the_teardown_snapshots_nothing_and_leaves_the_sources_playing()
    {
        var stopped = false;

        var reload = _plugins.TearDownForEngineSwap(() => stopped = true);

        Assert.False(stopped);
        Assert.Null(reload.GuitarChain);
        Assert.Null(reload.InstrumentPath);
    }

    [Fact]
    public void Forgetting_the_plugins_keeps_the_instrument_the_teardown_captured()
    {
        var reload = _plugins.ForgetPluginsLocked(new PluginHost.EngineSwapReload(null, @"C:\plugins\Captured.vst3", null));

        Assert.Equal(@"C:\plugins\Captured.vst3", reload.InstrumentPath);
    }

    [Theory]
    [InlineData(9.0, 4f)]
    [InlineData(-1.0, 0f)]
    [InlineData(1.5, 1.5f)]
    public void The_instrument_gain_is_the_fader_value_clamped_to_its_range(double fader, float gain)
    {
        _plugins.InstrumentVolume = fader;

        Assert.Equal(fader, _plugins.InstrumentVolume);
        Assert.Equal(gain, _plugins.ClampedInstrumentGain);
    }
}
