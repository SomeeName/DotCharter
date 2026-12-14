using System.Windows.Input;
using DotCharter.Presentation.Screens.Editor;
using DotCharter.Services.Editing.Maintenance;

namespace DotCharter.Tests.Presentation.Editor;

/// <summary>Each chord verb the menus, keys and palette bind runs its own maintenance call once and shows that call's outcome.</summary>
public sealed class ChordToolsViewModelTests
{
    [Theory]
    [InlineData("ApplyHandShapeTemplateToChordsCommand", "ApplyHandShapeTemplateToSelectedChords")]
    [InlineData("InsertVocalAtPlayheadCommand", "InsertVocalAtPlayhead")]
    [InlineData("ToggleChordSplitCommand", "ToggleSelectedChordSplit")]
    [InlineData("ToggleChordOnlyBoxCommand", "ToggleSelectedChordOnlyBox")]
    [InlineData("ToggleChordPassOtherNotesCommand", "ToggleSelectedChordPassOtherNotes")]
    [InlineData("ConvertToPowerChordSmallCommand", "ConvertSelectedNotesToPowerChord(False)")]
    [InlineData("ConvertToPowerChordBigCommand", "ConvertSelectedNotesToPowerChord(True)")]
    [InlineData("MergeNotesIntoChordCommand", "MergeSelectedNotesIntoChords")]
    [InlineData("ToggleOctaveFingeringCommand", "ToggleTwoFretOctaveFingering")]
    [InlineData("TogglePowerChordFingeringCommand", "TogglePowerChordFingering")]
    [InlineData("MutedStrumsToChordCommand", "ConvertMutedStrumsToChords")]
    [InlineData("ToggleGhostGemsCommand", "ToggleGhostGems")]
    [InlineData("TappedHarmonicCommand", "MakeTappedHarmonic")]
    [InlineData("SplitChordsIntoNotesCommand", "SplitSelectedChordsIntoNotes")]
    public void EachVerb_RunsItsOwnCall_AndShowsItsOutcome(string command, string expectedCall)
    {
        var (chords, recorder) = RecordingMaintenance.Create<IChordEditingMaintenance>();
        var state = new ProjectState();
        var vm = new ChordToolsViewModel(chords, state, FakeLocalization.KeysOnly());

        var verb = (ICommand)typeof(ChordToolsViewModel).GetProperty(command)!.GetValue(vm)!;
        verb.Execute(null);

        Assert.Equal([expectedCall], recorder.Calls);
        Assert.Equal(expectedCall, state.MainDisplayMessage);
    }

    [Fact]
    public void EveryVerbIsCovered()
    {
        var commands = typeof(ChordToolsViewModel).GetProperties().Count(p => typeof(ICommand).IsAssignableFrom(p.PropertyType));
        Assert.Equal(14, commands);
    }
}
