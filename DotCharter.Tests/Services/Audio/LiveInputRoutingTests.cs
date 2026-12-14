using DotCharter.Tone.Audio.Abstractions;
using DotCharter.Tone.Audio.Engine;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     <see cref="LiveInputRouting" /> without an engine: it still records every
///     seat's routing (the record is what a rebuild replays), mirrors seat 0's drop
///     tune back to the service, and tells the chart synth when the seat count changes.
/// </summary>
public sealed class LiveInputRoutingTests
{
    private readonly List<double> _seat0Semitones = [];
    private readonly List<int> _seat0Modes = [];
    private int _chartSeatChanges;

    private LiveInputRouting Create() => new(null, () => null, () => _chartSeatChanges++,
        _seat0Semitones.Add, _seat0Modes.Add);

    [Fact]
    public void Seat_0s_drop_tune_reaches_the_service_clamped_and_other_seats_do_not()
    {
        var routing = Create();

        routing.SetPlayerInputPitchShift(0, -2);
        routing.SetPlayerInputPitchShift(0, 5);
        routing.SetPlayerInputPitchShift(1, -3);
        routing.SetPlayerInputPitchShiftMode(0, 7);
        routing.SetPlayerInputPitchShiftMode(1, 1);

        Assert.Equal([-2.0, 0.0], _seat0Semitones);
        Assert.Equal([2], _seat0Modes);
    }

    [Fact]
    public void A_seat_count_change_tells_the_chart_synth_once_even_with_no_engine()
    {
        var routing = Create();

        routing.SetLiveInputOverride(new LiveInputSeatLayout(2, [0, 1]));
        routing.SetLiveInputOverride(new LiveInputSeatLayout(2, [1, 0]));

        Assert.Equal(2, routing.PlayerCount);
        Assert.Equal(1, _chartSeatChanges);

        routing.RestoreLiveInputBaseline();

        Assert.Equal(1, routing.PlayerCount);
        Assert.Equal(2, _chartSeatChanges);
    }

    [Fact]
    public void Every_capture_read_answers_empty_without_an_engine()
    {
        var routing = Create();
        var buffer = new float[16];

        Assert.Equal(0, routing.ReadInputCapture(buffer));
        Assert.Equal(0, routing.ReadInputCaptureWindow(buffer));
        Assert.Equal(0, routing.ReadPlayerInputCaptureWindow(1, buffer));
        Assert.False(routing.TryGetPlayerInputCaptureSync(1, out _, out _));
        Assert.Equal(0f, routing.GetAndResetPlayerInputPeak(1));
        Assert.Equal(0, routing.InputSampleRate);
    }
}
