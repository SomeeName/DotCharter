using System.Collections.ObjectModel;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Sync;
using DotCharter.Tests.Services.Editing.Proposals;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Tests.Presentation.Dialogs;

/// <summary>
///     Level generation stays open for the run, drives a status-bar task pill,
///     and closes (answers) only when the work is actually done. Staying open is
///     load-bearing rather than cosmetic: the modal scrim and
///     <c>GlobalChordGate</c> are what stop the live project being edited
///     between the coordinator's snapshot and its history node — so Esc is
///     REFUSED mid-run (<c>ICancelableDialog.TryCancel</c>).
/// </summary>
public sealed class LevelGenerationViewModelTests
{
    [Fact]
    public async Task Apply_StaysOpenWhileGenerating_AndStaysOpenAfterwardsForTheTable()
    {
        var maintenance = new GatedMaintenance();
        var vm = CreateViewModel(maintenance, out _);

        var apply = Apply(vm);
        Assert.True(maintenance.Started.Wait(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken),
            "generation never started");

        // Mid-run: the dialog has not answered, and it says it is working.
        Assert.False(vm.Result.IsCompleted);
        Assert.True(vm.IsBusy);

        maintenance.Release.Set();
        await apply;

        // The run is done, but the refreshed table is the point: Close answers true.
        Assert.False(vm.IsBusy);
        Assert.False(vm.Result.IsCompleted);
        Assert.True(vm.TryCancel());
        Assert.True(ChartEditHarness.Answer(vm.Result));
    }

    /// <summary>one row per phrase, one cell per level, and the uneven steps (a level that adds nothing, a jump past
    /// half of the top level) are the marked cells, each with its reason.</summary>
    [Fact]
    public void The_table_has_a_row_per_phrase_and_marks_the_uneven_steps()
    {
        var vm = WithArrangement(ChartLevelNoteCountsTests.WithLevels((1, 2), (1, 5), (12, 8)).Arrangement, new GatedMaintenance());

        Assert.Equal(["L1", "L2", "L3"], vm.LevelHeaders);
        Assert.True(vm.HasCounts);
        Assert.Equal(2, vm.CountRows.Count);
        var intro = vm.CountRows[0];
        Assert.Equal([false, true, true], intro.Cells.Select(c => c.IsMarked));
        Assert.All(intro.Cells.Where(c => c.IsMarked), c => Assert.False(string.IsNullOrWhiteSpace(c.Reason)));
        Assert.Null(intro.Cells[0].Reason);
        Assert.Equal("1 / 0", intro.Cells[0].Text);
    }

    [Fact]
    public async Task The_table_is_read_again_after_a_run_has_replaced_the_levels()
    {
        var arrangement = ChartLevelNoteCountsTests.WithLevels((12, 8)).Arrangement;
        var added = ChartLevelNoteCountsTests.WithLevels((1, 2), (6, 4)).Arrangement.Levels;
        var maintenance = new GatedMaintenance { OnGenerate = () => added.ToList().ForEach(arrangement.Levels.Add) };
        maintenance.Release.Set();
        var vm = WithArrangement(arrangement, maintenance);
        Assert.Single(vm.LevelHeaders);
        Assert.Equal("Cancel", vm.CancelLabel);

        await Apply(vm);

        Assert.Equal(3, vm.LevelHeaders.Count);
        Assert.Equal(3, vm.CountRows[0].Cells.Count);
        Assert.Equal("Close", vm.CancelLabel);
    }

    [Fact]
    public void Without_phrases_there_is_no_table()
    {
        var vm = WithArrangement(new Arrangement { Name = "Lead" }, new GatedMaintenance());

        Assert.False(vm.HasCounts);
        Assert.Empty(vm.CountRows);
    }

    private static LevelGenerationViewModel WithArrangement(Arrangement arrangement, ITestMaintenance maintenance)
    {
        var state = new ProjectState { ActiveArrangement = arrangement };
        return new LevelGenerationViewModel(maintenance, state, FakeLocalization.English(), new FakeAppLogger());
    }

    /// <summary>The pill is the surface that carries the work OUTSIDE the
    /// dialog — and it must be cleared however the run ends.</summary>
    [Fact]
    public async Task Apply_BeginsAndCompletesExactlyOneStatusBarTask()
    {
        var maintenance = new GatedMaintenance();
        var vm = CreateViewModel(maintenance, out var statusBar);
        maintenance.Release.Set();

        await Apply(vm);

        Assert.Equal(["level-generation"], statusBar.Begun);
        Assert.Equal(["level-generation"], statusBar.Completed);
    }

    [Fact]
    public async Task Apply_WhenTheToolThrows_StillClearsTheBusyStateAndThePill()
    {
        var maintenance = new GatedMaintenance { Throw = true };
        var vm = CreateViewModel(maintenance, out var statusBar);
        maintenance.Release.Set();

        await Assert.ThrowsAsync<InvalidOperationException>(() => Apply(vm));

        Assert.False(vm.IsBusy);
        Assert.False(ChartEditHarness.Answer(vm.Result));
        Assert.Equal(["level-generation"], statusBar.Completed);
    }

    /// <summary>Generation is ONE transaction that cannot be half-applied, so
    /// there is nothing to cancel — closing mid-run would only hide a stall that
    /// is still happening.</summary>
    [Fact]
    public async Task Cancel_WhileGenerating_DoesNotCloseTheDialogOutFromUnderTheRun()
    {
        var maintenance = new GatedMaintenance();
        var vm = CreateViewModel(maintenance, out _);

        var apply = Apply(vm);
        Assert.True(maintenance.Started.Wait(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken),
            "generation never started");

        vm.CancelCommand.Execute(null);
        Assert.False(vm.TryCancel(), "Esc must be refused while the run is in flight");
        Assert.False(vm.Result.IsCompleted);

        maintenance.Release.Set();
        await apply;
    }

    [Fact]
    public void Cancel_WhileIdle_ClosesTheDialog()
    {
        var vm = CreateViewModel(new GatedMaintenance(), out _);

        vm.CancelCommand.Execute(null);

        Assert.False(ChartEditHarness.Answer(vm.Result));
    }

    /// <summary>The dialog asks for the clamped INTEGER count, not the raw
    /// slider double.</summary>
    [Fact]
    public async Task Apply_ClampsAndRoundsTheRequestedLevelCount()
    {
        var maintenance = new GatedMaintenance();
        var vm = CreateViewModel(maintenance, out _);
        vm.LevelCount = 999;
        maintenance.Release.Set();

        await Apply(vm);

        Assert.Equal((int)vm.Maximum, maintenance.RequestedLevels);
    }

    // --------------------------------------------------------------- fixtures

    [Fact]
    public void The_subtitle_names_the_arrangement_and_the_levels_a_run_replaces()
    {
        var state = new ProjectState();
        var arrangement = new Arrangement { Name = "Rhythm" };
        arrangement.Levels.Add(new ChartLevel());
        arrangement.Levels.Add(new ChartLevel());
        state.ActiveArrangement = arrangement;

        var vm = new LevelGenerationViewModel(new GatedMaintenance(), state, FakeLocalization.English(),
            new FakeAppLogger());

        Assert.Contains("Rhythm", vm.Subtitle, StringComparison.Ordinal);
        Assert.Contains("2", vm.Subtitle, StringComparison.Ordinal);
    }

    [Fact]
    public void Conforms_to_its_contract()
    {
        // The rule waits for an async verb to finish, so the gate starts open, and
        // the run reports no progress: Progress<T> would call back on a pool thread
        // AFTER the task completed and land either side of the rule's after-read.
        var maintenance = new GatedMaintenance { ReportsProgress = false };
        maintenance.Release.Set();
        Assert.Empty(ContractConformanceTests.Violations(typeof(ILevelGenerationScreen),
            CreateViewModel(maintenance, out _)));
    }

    private static Task Apply(LevelGenerationViewModel vm) =>
        ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)vm.ApplyCommand).ExecuteAsync(null);

    private static LevelGenerationViewModel CreateViewModel(
        ITestMaintenance maintenance, out RecordingStatusBar statusBar)
    {
        statusBar = new RecordingStatusBar();
        return new LevelGenerationViewModel(maintenance, new ProjectState(), FakeLocalization.English(),
            new FakeAppLogger(), statusBar);
    }

    private sealed class RecordingStatusBar : IStatusBarService
    {
        public List<string> Begun { get; } = [];
        public List<string> Completed { get; } = [];

        public ObservableCollection<StatusBarMessage> RecentMessages { get; } = [];
        public ObservableCollection<StatusBarTask> ActiveTasks { get; } = [];

        public StatusBarTask BeginTask(string id, string label, bool indeterminate = true, Action? cancel = null)
        {
            Begun.Add(id);
            return new StatusBarTask(id, label, indeterminate);
        }

        public void ReportProgress(string id, double progress, string? newLabel = null) { }
        public void CompleteTask(string id) => Completed.Add(id);
        public void ClearMessages() { }
    }

    /// <summary>Blocks inside the async tool so the test can look at the dialog
    /// mid-run — the whole point of the change is what is on screen then.</summary>
    private sealed class GatedMaintenance : ITestMaintenance
    {
        public ManualResetEventSlim Started { get; } = new();
        public ManualResetEventSlim Release { get; } = new();
        public int RequestedLevels { get; private set; }
        public bool Throw { get; init; }
        public Action? OnGenerate { get; init; }
        public bool ReportsProgress { get; init; } = true;

        public async Task<CommandResult> GenerateLevelsAsync(int levelCount,
            IProgress<LevelGenerationProgress>? progress = null)
        {
            RequestedLevels = levelCount;
            Started.Set();
            await Task.Run(() => Release.Wait(TimeSpan.FromSeconds(60)));
            if (Throw) throw new InvalidOperationException("level generation exploded");
            OnGenerate?.Invoke();
            if (ReportsProgress) progress?.Report(new LevelGenerationProgress(levelCount, levelCount));
            return CommandResult.Done("Status_GenerateLevelsApplied", levelCount, "Lead");
        }

        // Nothing else on the coordinator is reachable from this dialog.
        public CommandResult GenerateLevels(int levelCount) => throw new NotSupportedException();
        public CommandResult FixChart(DotCharter.Services.Editing.Maintenance.FixChartGroups groups) => throw new NotSupportedException();
        public Task<DotCharter.Services.Editing.Maintenance.FixChartPreview> PreviewFixChartAsync(DotCharter.Services.Editing.Maintenance.FixChartGroups groups) => throw new NotSupportedException();
        public CommandResult RemoveDoubleStopChordNames() => throw new NotSupportedException();
        public bool RunAsSingleUndoStep(Action mutate) => throw new NotSupportedException();
        public CommandResult DeleteActiveArrangement() => throw new NotSupportedException();
        public CommandResult DeleteActiveVocalTrack() => throw new NotSupportedException();
        public CommandResult AutoFixChart() => throw new NotSupportedException();
        public CommandResult SquashLevels() => throw new NotSupportedException();
        public CommandResult ApplyDlcBuilderFixes(IReadOnlyList<Arrangement>? arrangements = null) => throw new NotSupportedException();
        public int FixExportFinding(DotCharter.Services.Export.Validation.ExportFixKind kind, Arrangement arrangement) =>
            throw new NotSupportedException();
        public int GenerateShowlights() => throw new NotSupportedException();
        public int TrimMetadataSpaces() => throw new NotSupportedException();
        public int AssignDlcKey(string key) => throw new NotSupportedException();
        public int CreateMissingToneDefinitions(Arrangement arrangement) => throw new NotSupportedException();
        public DotCharter.Services.Editing.Tones.ToneKeyRepairProposal? RepairUndefinedToneKey(string undefinedKey) =>
            throw new NotSupportedException();
        public CommandResult PropagatePhraseAtPlayhead() => throw new NotSupportedException();
        public CommandResult ApplyMidiDraft(DotCharter.Services.Parsing.Midi.MidiChartDraft draft, bool replaceBeatGrid)
            => throw new NotSupportedException();
        public CommandResult Refret() => throw new NotSupportedException();
        public CommandResult GenerateFhp() => throw new NotSupportedException();
        public CommandResult GenerateFhpForSelection() => throw new NotSupportedException();
        public CommandResult GenerateHandShapesForArrangement() => throw new NotSupportedException();
        public CommandResult ApplyHandShapeTemplateToSelectedChords() => throw new NotSupportedException();
        public CommandResult SetDefaultStartSilence(double seconds) => throw new NotSupportedException();
        public Task<CommandResult> AddSilenceAtBeginningAsync(double seconds) => throw new NotSupportedException();
        public Task<CommandResult> AddSilenceAtEndAsync(double seconds) => throw new NotSupportedException();
        public CommandResult AddMeasuresAtStart(int measureCount) => throw new NotSupportedException();
        public Task<CommandResult> PutFirstBeatAtAsync(double seconds) => throw new NotSupportedException();
        public CommandResult CopyStructureToOtherArrangements(bool fitToTarget = false) => throw new NotSupportedException();
        public ArrangementSyncOutcome SyncArrangement(Arrangement source, Arrangement target,
            ArrangementSyncOptions? options = null) =>
            throw new NotSupportedException();
        public CommandResult AddMeasuresAtEnd(int measureCount) => throw new NotSupportedException();
        public CommandResult InsertBeatAtPlayhead() => throw new NotSupportedException();
        public CommandResult InsertMeasuresAtPlayhead(int measureCount, MeasureInsertTempo? tempo = null) =>
            throw new NotSupportedException();

        public MeasureInsertTempo? PlayheadBarTempo() => throw new NotSupportedException();
        public CommandResult RemoveBeatAtPlayhead() => throw new NotSupportedException();
        public CommandResult AnchorEveryMeasure() => throw new NotSupportedException();
        public CommandResult RemoveAllAnchors() => throw new NotSupportedException();
        public CommandResult AlignBeatGridToNotes(double offsetMs) => throw new NotSupportedException();
        public CommandResult MoveBeatGrid(double offsetMs) => throw new NotSupportedException();
        public CommandResult ToggleBeatMapLock() => throw new NotSupportedException();
        public CommandResult InsertVocalAtPlayhead() => throw new NotSupportedException();
        public CommandResult ToggleSelectedChordSplit() => throw new NotSupportedException();
        public CommandResult ToggleSelectedChordOnlyBox() => throw new NotSupportedException();
        public CommandResult ToggleSelectedChordPassOtherNotes() => throw new NotSupportedException();
        public CommandResult ConvertSelectedNotesToPowerChord(bool big) => throw new NotSupportedException();
        public CommandResult ToggleTwoFretOctaveFingering() => throw new NotSupportedException();
        public CommandResult TogglePowerChordFingering() => throw new NotSupportedException();
        public CommandResult MergeSelectedNotesIntoChords() => throw new NotSupportedException();
        public CommandResult ConvertMutedStrumsToChords() => throw new NotSupportedException();
        public CommandResult SplitSelectedChordsIntoNotes() => throw new NotSupportedException();
        public CommandResult ToggleGhostGems() => throw new NotSupportedException();
        public CommandResult MakeTappedHarmonic() => throw new NotSupportedException();
    }
}
