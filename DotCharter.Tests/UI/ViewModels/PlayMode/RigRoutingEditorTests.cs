using DotCharter.Tone.Audio.Dsp;
using DotCharter.Tone.UI.ViewModels.PlayMode;

namespace DotCharter.Tests.UI.ViewModels.PlayMode;

/// <summary>The routing toolbar as its own collaborator, driven through
/// <c>PedalboardViewModel.Routing</c> over the in-memory fake chain: one
/// splitter + one merger, re-width in place, serial removes every junction.</summary>
public sealed class RigRoutingEditorTests
{
    private static IReadOnlyList<DspModuleType> Catalog() =>
    [
        new DspModuleType("overdrive", "Overdrive", [new DspParamInfo("drive", "Drive", 0f, 1f, 0.5f)]),
        new DspModuleType("delay", "Delay", [new DspParamInfo("mix", "Mix", 0f, 1f, 0.3f)]),
        new DspModuleType("splitter", "Splitter", [new DspParamInfo("enabledBranches", "Branches", 2f, 3f, 2f)]),
        new DspModuleType("merger", "Merger", [new DspParamInfo("mode", "Mode", 0f, 1f, 0f)]),
    ];

    private static (PedalboardViewModel Board, FakeDspChainService Dsp) NewRig()
    {
        var dsp = new FakeDspChainService(Catalog());
        var board = TestRigBuilders.Pedalboard(dsp, new FakeDspTonePresetService(), FakeLocalization.English());
        board.AddGear(board.AvailableModules.First(m => m.Id == "overdrive"));
        board.AddGear(board.AvailableModules.First(m => m.Id == "delay"));
        return (board, dsp);
    }

    private static string[] Chain(FakeDspChainService dsp) => dsp.GetNodes().Select(n => n.ModuleTypeId).ToArray();

    [Fact]
    public void Split2_WrapsTheSelectedPedalInOneSplitterMergerPair()
    {
        var (board, dsp) = NewRig();
        board.SelectedNode = board.Nodes[1];

        board.Routing.RoutingSplit2Command.Execute(null);

        Assert.Equal(["overdrive", "splitter", "delay", "merger"], Chain(dsp));
        Assert.Equal(2, board.Routing.RoutingBranches);
        Assert.True(board.Routing.IsRoutingSplit2);
    }

    [Fact]
    public void ASecondSplit_ReWidthsTheRegion_NeverBuildsASecondPair()
    {
        var (board, dsp) = NewRig();
        board.Routing.RoutingSplit2Command.Execute(null);

        board.Routing.RoutingSplit3Command.Execute(null);

        Assert.Single(Chain(dsp), id => id == "splitter");
        Assert.Single(Chain(dsp), id => id == "merger");
        Assert.True(board.Routing.IsRoutingSplit3);
    }

    [Fact]
    public void Serial_RemovesEveryJunction_AndKeepsThePedals()
    {
        var (board, dsp) = NewRig();
        board.Routing.RoutingSplit2Command.Execute(null);
        var raised = new List<string?>();
        board.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        board.Routing.RoutingSerialCommand.Execute(null);

        Assert.Equal(["overdrive", "delay"], Chain(dsp));
        Assert.True(board.Routing.IsRoutingSerial);
        Assert.Contains(nameof(PedalboardViewModel.IsRoutingSerial), raised);
    }
}
