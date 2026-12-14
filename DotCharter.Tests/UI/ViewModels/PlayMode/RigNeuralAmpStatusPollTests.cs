using DotCharter.Tone.Audio.Dsp;
using DotCharter.Tone.UI.ViewModels.PlayMode;

namespace DotCharter.Tests.UI.ViewModels.PlayMode;

/// <summary>The bounded neural-amp badge poll on its own: its stop
/// condition and its inert-without-a-UI-thread rule. No board, no Avalonia.</summary>
public sealed class RigNeuralAmpStatusPollTests
{
    private static FakeDspChainService Chain() => new(
    [
        new DspModuleType("namamp", "Neural Amp", [new DspParamInfo("loaded", "Loaded", 0f, 1f, 0f)]),
        new DspModuleType("overdrive", "Overdrive", [new DspParamInfo("drive", "Drive", 0f, 1f, 0.5f)]),
    ]);

    [Fact]
    public void AChainWithNoNeuralAmp_CountsAsLoaded()
    {
        var dsp = Chain();
        dsp.AddNode("overdrive");

        Assert.True(RigNeuralAmpStatusPoll.AllNeuralAmpsLoaded(dsp));
    }

    [Fact]
    public void TheStopCondition_WaitsForEveryNeuralAmp()
    {
        var dsp = Chain();
        var first = dsp.AddNode("namamp")!;
        var second = dsp.AddNode("namamp")!;

        Assert.False(RigNeuralAmpStatusPoll.AllNeuralAmpsLoaded(dsp));
        dsp.SetParam(first.NodeId, "loaded", 1f);
        Assert.False(RigNeuralAmpStatusPoll.AllNeuralAmpsLoaded(dsp));
        dsp.SetParam(second.NodeId, "loaded", 1f);
        Assert.True(RigNeuralAmpStatusPoll.AllNeuralAmpsLoaded(dsp));
    }

    [Fact]
    public void WithoutAUiDispatcher_SchedulingStartsNothing()
    {
        var refreshed = 0;
        var poll = new RigNeuralAmpStatusPoll(null, Chain, () => refreshed++);

        poll.Schedule();

        Assert.Null(poll.Current);
        Assert.Equal(0, refreshed);
    }
}
