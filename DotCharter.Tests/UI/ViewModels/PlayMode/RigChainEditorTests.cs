using DotCharter.Tone.Audio.Dsp;
using DotCharter.Tone.UI.ViewModels.PlayMode;

namespace DotCharter.Tests.UI.ViewModels.PlayMode;

/// <summary>The board's structural edits as their own collaborator,
/// driven through <c>PedalboardViewModel.ChainEdits</c> over the in-memory fake
/// chain. No Avalonia instance.</summary>
public sealed class RigChainEditorTests
{
    private static IReadOnlyList<DspModuleType> Catalog() =>
    [
        new DspModuleType("overdrive", "Overdrive", [new DspParamInfo("drive", "Drive", 0f, 1f, 0.5f)]),
        new DspModuleType("delay", "Delay", [new DspParamInfo("mix", "Mix", 0f, 1f, 0.3f)]),
        new DspModuleType("splitter", "Splitter", [new DspParamInfo("enabledBranches", "Branches", 2f, 3f, 2f)]),
        new DspModuleType("merger", "Merger", [new DspParamInfo("mode", "Mode", 0f, 1f, 0f)]),
    ];

    private static (PedalboardViewModel Board, RigChainEditor Edits, FakeDspChainService Dsp) NewRig()
    {
        var dsp = new FakeDspChainService(Catalog());
        var board = TestRigBuilders.Pedalboard(dsp, new FakeDspTonePresetService(), FakeLocalization.English());
        return (board, board.ChainEdits, dsp);
    }

    private static DspModuleType Type(PedalboardViewModel board, string id) => board.AvailableModules.First(m => m.Id == id);

    private static string[] Chain(FakeDspChainService dsp) => dsp.GetNodes().Select(n => n.ModuleTypeId).ToArray();

    [Fact]
    public void Remove_ThenUndo_PutsTheUnitBackWhereItWas_WithItsValues()
    {
        var (board, edits, dsp) = NewRig();
        edits.AddGear(Type(board, "overdrive"));
        var delay = edits.AddGear(Type(board, "delay"))!;
        edits.AddGear(Type(board, "overdrive"));
        delay.Params.First(p => p.Id == "mix").Value = 0.9f;

        edits.RemoveCommand.Execute(delay);
        Assert.Equal(["overdrive", "overdrive"], Chain(dsp));
        Assert.True(edits.CanUndoRemove);
        Assert.Equal("delay", edits.LastRemoved?.ModuleTypeId);

        var restored = edits.RestoreLastRemoved()!;

        Assert.Equal(["overdrive", "delay", "overdrive"], Chain(dsp));
        Assert.Equal(0.9f, restored.Params.First(p => p.Id == "mix").Value, 3);
        Assert.False(edits.CanUndoRemove); // the snapshot is spent
    }

    [Fact]
    public void ARemovalTheChainRefuses_LeavesTheBoardAndTheUndoAlone()
    {
        var (board, edits, dsp) = NewRig();
        var drive = edits.AddGear(Type(board, "overdrive"))!;
        dsp.FailRemove = true;

        edits.RemoveCommand.Execute(drive);

        Assert.Single(board.Nodes);
        Assert.Null(edits.LastRemoved);
    }

    [Fact]
    public void CopyThenPaste_AddsACopyAfterTheAnchor_AndSelectsIt()
    {
        var (board, edits, dsp) = NewRig();
        var drive = edits.AddGear(Type(board, "overdrive"))!;
        edits.AddGear(Type(board, "delay"));
        drive.Params[0].Value = 0.2f;

        Assert.False(edits.PasteCommand.CanExecute(null));
        edits.CopyCommand.Execute(drive);
        Assert.True(edits.CanPaste);
        edits.PasteCommand.Execute(drive);

        Assert.Equal(["overdrive", "overdrive", "delay"], Chain(dsp));
        Assert.Same(board.Nodes[1], board.SelectedNode);
        Assert.Equal(0.2f, board.Nodes[1].Params[0].Value, 3);
    }

    [Fact]
    public void AJunction_IsNeitherDuplicatedNorSnapshotted()
    {
        var (board, edits, _) = NewRig();
        var splitter = edits.AddGear(Type(board, "splitter"))!;

        Assert.False(edits.DuplicateCommand.CanExecute(splitter));
        Assert.Null(edits.DuplicateNode(splitter));
        Assert.False(edits.ReplaceCommand.CanExecute(new RigModuleReplacement(splitter, Type(board, "delay"))));
    }

    [Fact]
    public void AddingASplitter_PairsExactlyOneMergerRightAfterIt()
    {
        var (board, edits, dsp) = NewRig();
        edits.AddGear(Type(board, "overdrive"));

        edits.AddGear(Type(board, "splitter"));

        Assert.Equal(["overdrive", "splitter", "merger"], Chain(dsp));
    }

    [Fact]
    public void MoveTo_ReordersNativelyThenMirrors_AndRejectsABadIndex()
    {
        var (board, edits, dsp) = NewRig();
        var drive = edits.AddGear(Type(board, "overdrive"))!;
        edits.AddGear(Type(board, "delay"));

        Assert.False(edits.MoveTo(drive, 5));
        Assert.True(edits.MoveTo(drive, 1));

        Assert.Equal(["delay", "overdrive"], Chain(dsp));
        Assert.Same(drive, board.Nodes[1]);
    }
}
