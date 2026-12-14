using DotCharter.Tone.Audio.Engine;
using JuceSharp;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     The engine host (#1755): the rebuild replay list, the create-with-fallback walk and the config gate,
///     driven without a device. The replays here never touch the engine they are handed, so none is built.
/// </summary>
public sealed class AudioEngineHostTests
{
    private readonly FakeAppLogger _logger = new();

    private AudioEngineHost NewHost() => new(_logger, null, FakeLocalization.KeysOnly());

    [Fact]
    public void A_rebuild_replays_the_seat_state_first_then_the_master_bus_in_registration_order()
    {
        var host = NewHost();
        var order = new List<string>();
        host.AddMasterBusState("gains", _ => order.Add("gains"));
        host.AddSeatState("rigs", _ => order.Add("rigs"));
        host.AddMasterBusState("limiter", _ => order.Add("limiter"));
        host.AddSeatState("routing", _ => order.Add("routing"));

        host.ReplayAll(null!);

        Assert.Equal(["rigs", "routing", "gains", "limiter"], order);
    }

    [Fact]
    public void An_in_place_device_change_re_asserts_only_the_seat_state()
    {
        var host = NewHost();
        var order = new List<string>();
        host.AddSeatState("rigs", _ => order.Add("rigs"));
        host.AddMasterBusState("gains", _ => order.Add("gains"));

        host.ReplaySeatState(null!);

        Assert.Equal(["rigs"], order);
    }

    [Fact]
    public void One_failing_replay_costs_that_setting_only_and_is_logged_by_name()
    {
        var host = NewHost();
        var order = new List<string>();
        host.AddMasterBusState("parametric EQ", _ => throw new EntryPointNotFoundException("dca_engine_set_eq"));
        host.AddMasterBusState("master limiter", _ => order.Add("limiter"));

        host.ReplayAll(null!);

        Assert.Equal(["limiter"], order);
        Assert.Contains(_logger.Entries, e => e.Message.Contains("parametric EQ", StringComparison.Ordinal));
    }

    [Fact]
    public void The_fallback_walk_returns_the_first_engine_that_opens_and_the_config_it_used()
    {
        var host = NewHost();
        var tried = new List<AudioDriver>();
        var cfg = new JuceEngineConfig { PreferredDriver = AudioDriver.Wasapi, OutputDeviceId = "Speakers", InputChannels = 2 };

        var engine = host.CreateWithFallback(cfg, attempt =>
        {
            tried.Add(attempt.PreferredDriver);
            return attempt.PreferredDriver == AudioDriver.Wasapi ? throw new InvalidOperationException("busy") : "engine";
        }, out var used);

        Assert.Equal("engine", engine);
        Assert.Equal([AudioDriver.Wasapi, AudioDriver.Default], tried);
        Assert.Equal(AudioDriver.Default, used.PreferredDriver);
        Assert.Equal(2, used.InputChannels);
        Assert.Null(host.Current);
    }

    [Fact]
    public void With_every_attempt_failing_the_walk_returns_null_and_keeps_the_requested_config()
    {
        var host = NewHost();
        var cfg = new JuceEngineConfig { PreferredDriver = AudioDriver.Wasapi };

        var engine = host.CreateWithFallback<string>(cfg, _ => throw new InvalidOperationException("no device"), out var used);

        Assert.Null(engine);
        Assert.Same(cfg, used);
        Assert.Contains(_logger.Entries, e => e.Level == "ERROR");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Without_an_engine_an_in_place_change_is_handled_only_when_the_fallback_is_forbidden(bool allowFallback, bool handled)
    {
        var host = NewHost();
        var reasserted = false;

        Assert.Equal(handled, host.TryReconfigureInPlace(new JuceEngineConfig(), allowFallback, _ => reasserted = true));
        Assert.False(reasserted);
        Assert.Null(host.ActiveConfig);
    }

    [Fact]
    public void A_config_change_runs_under_the_config_gate_and_releases_it()
    {
        var host = NewHost();
        var heldInside = false;

        host.RunConfigGated("Engine restart", () => heldInside = Monitor.IsEntered(host.ConfigGate));

        Assert.True(heldInside);
        Assert.False(Monitor.IsEntered(host.ConfigGate));
    }
}
