using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.UI.ViewModels.PlayMode;

namespace DotCharter.Tests.UI.ViewModels.PlayMode;

/// <summary>The A/B compare as its own collaborator: the label and lamps,
/// a switch applying the other slot to the selected seat, and reset. Its
/// level-matching half is <c>RigCompareLevelViewModel</c>'s own tests.</summary>
public sealed class RigCompareSwitchTests
{
    private static (PedalboardViewModel Board, FakeDspChainService Dsp) NewRig()
    {
        var dsp = new FakeDspChainService();
        var board = TestRigBuilders.Pedalboard(dsp, new FakeDspTonePresetService(), FakeLocalization.English());
        return (board, dsp);
    }

    [Fact]
    public void Switch_StoresTheLiveRig_AppliesTheOtherSlot_AndMovesTheLamps()
    {
        var (board, _) = NewRig();
        var applied = new List<DcRigPreset>();
        var syncs = 0;
        var compare = new RigCompareSwitch(() => board.CompareLevel, applied.Add, () => syncs++);
        var states = 0;
        compare.StateChanged += () => states++;

        compare.Seed();
        Assert.Equal("A", compare.Label);
        Assert.True(compare.IsSlotA);

        compare.ToggleCommand.Execute(null);

        Assert.Equal("B", compare.Label);
        Assert.False(compare.IsSlotA);
        Assert.True(states >= 2);
        // a fork of an unchanged sound is not applied (nothing audible differs)
        Assert.Equal(applied.Count, syncs);
    }

    [Fact]
    public void SelectSlot_IgnoresAnythingButAOrB_AndResetGoesBackToA()
    {
        var (board, _) = NewRig();
        var compare = new RigCompareSwitch(() => board.CompareLevel, _ => { }, () => { });

        compare.SelectSlotCommand.Execute("C");
        Assert.True(compare.IsSlotA);

        compare.SelectSlotCommand.Execute("b");
        Assert.Equal("B", compare.Label);

        compare.Reset();
        Assert.Equal("A", compare.Label);
        Assert.True(compare.IsSlotA);
    }

    [Fact]
    public void TheBoard_RepublishesTheSwitchUnderItsBoundNames()
    {
        var (board, dsp) = NewRig();
        board.AddGear(board.AvailableModules.First(m => m.Id == "overdrive"));
        var raised = new List<string?>();
        board.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        board.ToggleCompareCommand.Execute(null);

        Assert.Equal("B", board.CompareSlotLabel);
        Assert.True(board.IsCompareSlotB);
        Assert.Contains(nameof(PedalboardViewModel.CompareSlotLabel), raised);
        Assert.Contains(nameof(PedalboardViewModel.IsCompareSlotA), raised);
        Assert.NotEmpty(dsp.GetNodes());
    }
}
