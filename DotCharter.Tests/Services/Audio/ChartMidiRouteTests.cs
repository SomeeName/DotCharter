using DotCharter.Tone.Audio.Midi;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     The chart MIDI route (#1755): the WinMM device it remembers while an instrument plug-in holds the route,
///     and the hand-back to that device, which never runs during teardown. Every case keeps the route held by
///     the instrument, so no MIDI device is opened.
/// </summary>
public sealed class ChartMidiRouteTests
{
    private int _holdQuestions;
    private bool _disposing;

    private ChartMidiRoute NewRoute() =>
        new(new ChartMidiPreview(() => null, () => true, () => false), () => null,
            () => { _holdQuestions++; return true; }, () => _disposing, new FakeAppLogger());

    [Fact]
    public void A_device_chosen_while_the_instrument_holds_the_route_is_remembered_and_the_sink_is_left_alone()
    {
        if (!WinMMMidiOutput.IsSupported) return;
        var route = NewRoute();
        Assert.False(route.HasDevice);

        route.ApplyDevice(-1);

        Assert.True(route.HasDevice);
        lock (route.Gate) Assert.IsType<NullMidiOutput>(route.SinkLocked);
    }

    [Fact]
    public void The_hand_back_to_the_device_is_skipped_while_the_service_is_torn_down()
    {
        if (!WinMMMidiOutput.IsSupported) return;
        var route = NewRoute();
        route.ApplyDevice(-1);
        var asked = _holdQuestions;

        _disposing = true;
        route.ReturnToDevice();
        Assert.Equal(asked, _holdQuestions);

        _disposing = false;
        route.ReturnToDevice();
        Assert.Equal(asked + 1, _holdQuestions);
    }

    [Fact]
    public void Without_a_chosen_device_there_is_nothing_to_hand_back_to()
    {
        var route = NewRoute();

        route.ReturnToDevice();

        Assert.Equal(0, _holdQuestions);
    }

    [Fact]
    public void Releasing_and_closing_leave_a_silent_sink()
    {
        var route = NewRoute();

        route.ReleaseToNull();
        lock (route.Gate) Assert.IsType<NullMidiOutput>(route.SinkLocked);
        route.Close();
        lock (route.Gate) Assert.IsType<NullMidiOutput>(route.SinkLocked);
    }
}
