using System.Windows.Input;
using DotCharter.Presentation.Screens.Editor;
using DotCharter.Services.Editing.Maintenance;

namespace DotCharter.Tests.Presentation.Editor;

/// <summary>The Tempo map menu's beat verbs run their own call, and the Lock beat map checkmark follows the open project.</summary>
public sealed class TempoMapToolsViewModelTests
{
    private static (TempoMapToolsViewModel Vm, RecordingMaintenance Recorder, ProjectState State) Create()
    {
        var (tempo, recorder) = RecordingMaintenance.Create<ITempoMapMaintenance>();
        var state = new ProjectState();
        return (new TempoMapToolsViewModel(tempo, state, FakeLocalization.KeysOnly()), recorder, state);
    }

    [Theory]
    [InlineData("InsertBeatAtPlayheadCommand", "InsertBeatAtPlayhead")]
    [InlineData("RemoveBeatAtPlayheadCommand", "RemoveBeatAtPlayhead")]
    [InlineData("AnchorEveryMeasureCommand", "AnchorEveryMeasure")]
    [InlineData("RemoveAllAnchorsCommand", "RemoveAllAnchors")]
    [InlineData("ToggleBeatMapLockCommand", "ToggleBeatMapLock")]
    public void EachVerb_RunsItsOwnCall_AndShowsItsOutcome(string command, string expectedCall)
    {
        var (vm, recorder, state) = Create();

        ((ICommand)typeof(TempoMapToolsViewModel).GetProperty(command)!.GetValue(vm)!).Execute(null);

        Assert.Equal([expectedCall], recorder.Calls);
        Assert.Equal(expectedCall, state.MainDisplayMessage);
    }

    [Fact]
    public void OpeningAnotherProject_ReannouncesTheCheckmark()
    {
        var (vm, _, state) = Create();
        state.ActiveProject = new ChartProject { IsBeatMapLocked = false };
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        state.ActiveProject = new ChartProject { IsBeatMapLocked = true };

        Assert.True(vm.IsBeatMapLocked);
        Assert.Contains(nameof(TempoMapToolsViewModel.IsBeatMapLocked), raised);
    }

    [Fact]
    public void Toggling_ReannouncesTheCheckmark_AfterTheFlagFlipped()
    {
        var (vm, recorder, state) = Create();
        state.ActiveProject = new ChartProject();
        recorder.OnCall = () => state.ActiveProject!.IsBeatMapLocked = !state.ActiveProject.IsBeatMapLocked;
        var seen = new List<bool>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TempoMapToolsViewModel.IsBeatMapLocked)) seen.Add(vm.IsBeatMapLocked);
        };

        vm.ToggleBeatMapLockCommand.Execute(null);

        Assert.Equal([true], seen);
    }

    [Fact]
    public void AnUndoBehindTheMenu_IsPickedUpByRefresh()
    {
        var (vm, _, _) = Create();
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.RefreshBeatMapLock();

        Assert.Equal([nameof(TempoMapToolsViewModel.IsBeatMapLocked)], raised);
    }
}
