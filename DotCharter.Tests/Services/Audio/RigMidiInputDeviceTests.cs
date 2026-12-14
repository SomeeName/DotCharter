using DotCharter.Tone.Audio.Midi;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     The rig's MIDI control input (#1755): choosing, clearing and the teardown guard, driven without an engine so
///     no device is ever opened. Plus the chart MIDI axis shift the preview and its flush share.
/// </summary>
public sealed class RigMidiInputDeviceTests
{
    private readonly object _gate = new();
    private bool _disposing;
    private int _statusChanges;
    private readonly RigMidiInput _input;

    public RigMidiInputDeviceTests()
    {
        _input = new RigMidiInput(_gate, () => null, () => _disposing);
        _input.RigMidiInputStatusChanged += () => _statusChanges++;
    }

    [Fact]
    public void Clearing_the_device_succeeds_closes_the_input_and_tells_the_subscribers()
    {
        var before = _input.RigMidiInputGeneration;

        Assert.True(_input.SelectRigMidiInput(null));

        Assert.Equal(1, _statusChanges);
        Assert.True(_input.RigMidiInputGeneration > before);
        Assert.False(_input.RigMidiInputConnected);
        Assert.Null(_input.RigMidiInputError);
    }

    [Fact]
    public void A_device_chosen_before_the_engine_waits_for_it()
    {
        Assert.False(_input.SelectRigMidiInput("Pedal board"));

        Assert.False(_input.RigMidiInputConnected);
        Assert.Null(_input.RigMidiInputError);
        Assert.Equal(1, _statusChanges);
    }

    [Fact]
    public void Nothing_is_chosen_once_the_service_is_being_torn_down()
    {
        _disposing = true;

        Assert.False(_input.SelectRigMidiInput(null));

        Assert.Equal(0, _statusChanges);
    }

    [Theory]
    [InlineData(12.0, 5.0, 7.0)]
    [InlineData(0.0, 20.0, -20.0)]
    public void The_chart_midi_runs_ahead_by_the_instrument_latency_less_the_midi_offset(double latency, double offset,
        double expected) => Assert.Equal(expected, ChartMidiPlayback.AxisShiftMs(latency, offset));
}
