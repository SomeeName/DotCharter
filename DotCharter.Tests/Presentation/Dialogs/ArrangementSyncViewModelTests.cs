using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Sync;

namespace DotCharter.Tests.Presentation.Dialogs;

/// <summary>
///     Arrangement ▸ Sync sounds: the operation OVERWRITES, so the dialog says
///     what a pair would change before anything is pressed, and Apply stays off
///     while the pair would change nothing.
/// </summary>
public sealed class ArrangementSyncViewModelTests
{
    private static ChartEditHarness TwoArrangements(bool shared)
    {
        var h = new ChartEditHarness();
        var rhythm = new Arrangement { Name = "Rhythm" };
        rhythm.Levels.Add(new ChartLevel { DifficultyIndex = 0 });
        h.Project.Arrangements.Add(rhythm);
        if (shared)
        {
            var position = h.Editor.SnapToGrid(500);
            // The same sound in both, charted differently: the sync would carry the accent across.
            h.Project.Arrangements[0].Levels[0].Notes.Add(
                new GuitarNote { Position = position, StringIndex = 2, Fret = 5, Accent = true });
            rhythm.Levels[0].Notes.Add(new GuitarNote { Position = position, StringIndex = 2, Fret = 5 });
        }

        return h;
    }

    private static (ArrangementSyncViewModel Vm, RecordingProxy Maintenance) Open(ChartEditHarness h)
    {
        var (maintenance, recorder) = RecordingProxy.Create<ITestMaintenance>();
        return (new ArrangementSyncViewModel(h.State, maintenance, FakeLocalization.English(), new FakeAppLogger()),
            recorder);
    }

    [Fact]
    public void It_opens_on_the_active_arrangement_as_source_and_the_next_one_as_target()
    {
        var h = TwoArrangements(shared: true);
        h.State.ActiveArrangement = h.Project.Arrangements[1];

        var (vm, _) = Open(h);

        Assert.Equal(["Lead", "Rhythm"], vm.Arrangements);
        Assert.Equal((1, 0), (vm.SourceIndex, vm.TargetIndex));
    }

    [Fact]
    public void A_different_capo_previews_the_change_and_says_how_many_open_strings_are_skipped()
    {
        var h = TwoArrangements(shared: true);
        h.Project.Arrangements[0].Capo = 2;
        var position = h.Editor.SnapToGrid(1000);
        h.Project.Arrangements[0].Levels[0].Notes.Add(new GuitarNote { Position = position, StringIndex = 1, Fret = 0, Accent = true });
        h.Project.Arrangements[1].Levels[0].Notes.Add(new GuitarNote { Position = position, StringIndex = 1, Fret = 0 });

        var (vm, _) = Open(h);

        Assert.True(vm.CanApply);
        Assert.EndsWith("\n" + FakeLocalization.English().Format("ArrangementSync_OpenStringsSkipped", 1), vm.Preview,
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_pair_that_shares_sounds_previews_the_change_and_Apply_syncs_it()
    {
        var h = TwoArrangements(shared: true);
        var (vm, maintenance) = Open(h);

        Assert.True(vm.CanApply);
        Assert.NotEqual(FakeLocalization.English()["ArrangementSync_NothingShared"], vm.Preview);

        vm.ApplyCommand.Execute(null);

        Assert.StartsWith("SyncArrangement(", Assert.Single(maintenance.Calls), StringComparison.Ordinal);
        var (_, args) = Assert.Single(maintenance.Invocations);
        Assert.Same(h.Project.Arrangements[0], args[0]);
        Assert.Same(h.Project.Arrangements[1], args[1]);
        Assert.Equal(ArrangementSyncFeatures.All, Assert.IsType<ArrangementSyncOptions>(args[2]).Features);
        Assert.True(ChartEditHarness.Answer(vm.Result));
    }

    [Fact]
    public void Swap_swaps_the_pair_and_refreshes_the_preview()
    {
        var h = TwoArrangements(shared: true);
        var (vm, maintenance) = Open(h);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.SwapCommand.Execute(null);
        vm.ApplyCommand.Execute(null);

        Assert.Equal((1, 0), (vm.SourceIndex, vm.TargetIndex));
        Assert.Contains(nameof(IArrangementSyncScreen.SourceIndex), changed);
        Assert.Contains(nameof(IArrangementSyncScreen.TargetIndex), changed);
        Assert.Same(h.Project.Arrangements[1], maintenance.Invocations.Single().Args[0]);
    }

    [Fact]
    public void The_same_arrangement_twice_or_nothing_shared_leaves_Apply_off()
    {
        var h = TwoArrangements(shared: false);
        var (vm, maintenance) = Open(h);
        Assert.False(vm.CanApply);
        Assert.Equal(FakeLocalization.English()["ArrangementSync_NothingShared"], vm.Preview);

        vm.TargetIndex = vm.SourceIndex;
        Assert.False(vm.CanApply);
        Assert.Equal(FakeLocalization.English()["ArrangementSync_PickTwo"], vm.Preview);

        vm.ApplyCommand.Execute(null);
        Assert.Empty(maintenance.Calls);
        Assert.False(vm.Result.IsCompleted);
    }

    /// <summary>
    ///     #913: a 7-string and its 6-string twin match by pitch, and the preview says what
    ///     carries over and what stays behind — its own wording, not the same-strings one.
    /// </summary>
    [Theory]
    [InlineData(true, "ArrangementSync_PreviewByPitch(1, 1, 0, 0, 1, 0, 0)")]
    [InlineData(false, "ArrangementSync_NothingSharedByPitch")]
    public void A_pair_on_different_strings_previews_by_pitch(bool shared, string expected)
    {
        var h = TwoArrangements(shared: false);
        var seven = h.Project.Arrangements[0];
        var six = h.Project.Arrangements[1];
        seven.StringCount = 7;
        foreach (var step in new[] { -2, 0, 0, 0, 0, 0, 0 }) seven.TuningPitches.Add(new TuningOffset(step));
        six.StringCount = 6;
        foreach (var step in new[] { -2, 0, 0, 0, 0, 0 }) six.TuningPitches.Add(new TuningOffset(step));
        var position = h.Editor.SnapToGrid(500);
        seven.Levels[0].Notes.Add(new GuitarNote { Position = position, StringIndex = 3, Fret = 5 });
        seven.Levels[0].Notes.Add(new GuitarNote { Position = position, StringIndex = 0, Fret = 3 });
        seven.Levels[0].Anchors.Add(new FretAnchor(position, 5, 4));
        six.Levels[0].Notes.Add(new GuitarNote { Position = position, StringIndex = shared ? 2 : 0, Fret = 5 });

        var (maintenance, _) = RecordingProxy.Create<ITestMaintenance>();
        var vm = new ArrangementSyncViewModel(h.State, maintenance, FakeLocalization.KeysOnly(), new FakeAppLogger());

        Assert.Equal(expected, vm.Preview);
        Assert.Equal(shared, vm.CanApply);
    }

    /// <summary>
    ///     #914: a re-voiced chord is a learned mapping, and the preview says what the rule
    ///     pass carries between its occurrences instead of "nothing would be copied".
    /// </summary>
    [Fact]
    public void A_re_voiced_chord_previews_the_rule_pass()
    {
        var h = TwoArrangements(shared: false);
        var seven = h.Project.Arrangements[0];
        var six = h.Project.Arrangements[1];
        seven.StringCount = 7;
        foreach (var step in new[] { -2, 0, 0, 0, 0, 0, 0 }) seven.TuningPitches.Add(new TuningOffset(step));
        six.StringCount = 6;
        foreach (var step in new[] { -2, 0, 0, 0, 0, 0 }) six.TuningPitches.Add(new TuningOffset(step));
        var position = h.Editor.SnapToGrid(500);
        var low = new Chord { Position = position };
        low.ChordNotes.Add(new ChordNote { StringIndex = 0, Fret = 2 });
        low.ChordNotes.Add(new ChordNote { StringIndex = 1, Fret = 2 });
        seven.Levels[0].Chords.Add(low);
        var reVoiced = new Chord { Position = position };
        reVoiced.ChordNotes.Add(new ChordNote { StringIndex = 0, Fret = 4 });
        reVoiced.ChordNotes.Add(new ChordNote { StringIndex = 1, Fret = 2 });
        six.Levels[0].Chords.Add(reVoiced);

        var (maintenance, _) = RecordingProxy.Create<ITestMaintenance>();
        var vm = new ArrangementSyncViewModel(h.State, maintenance, FakeLocalization.KeysOnly(), new FakeAppLogger());

        Assert.Equal("ArrangementSync_PreviewByRule(1, 0, 0, 0, 0)", vm.Preview);
        Assert.False(vm.CanApply);
    }

    /// <summary>#1383: the picked kinds of edit and measures go into the preview and into Apply.</summary>
    [Fact]
    public void The_picked_kinds_of_edit_and_measures_drive_the_preview_and_Apply()
    {
        var h = TwoArrangements(shared: true);
        var (vm, maintenance) = Open(h);
        Assert.True(vm.CopyTechniques && vm.CopyFingerings && vm.CopyHandShapes && vm.CopyAnchors);
        Assert.True(vm.MeasureCount > 1);
        Assert.Equal((1, vm.MeasureCount), ((int)vm.FromMeasure, (int)vm.ToMeasure));

        vm.CopyTechniques = false;
        vm.CopyFingerings = false;
        vm.CopyHandShapes = false;
        vm.CopyAnchors = false;
        Assert.False(vm.CanApply);
        Assert.Equal(FakeLocalization.English()["ArrangementSync_NoFeature"], vm.Preview);

        // Only anchors: the accent the pair differs in no longer counts.
        vm.CopyAnchors = true;
        Assert.False(vm.CanApply);
        vm.CopyTechniques = true;
        Assert.True(vm.CanApply);

        vm.FromMeasure = 2;
        vm.ToMeasure = 1;
        Assert.False(vm.CanApply);
        Assert.Equal(FakeLocalization.English()["ArrangementSync_BadRange"], vm.Preview);

        // The accented note is in measure 1 (at 500 ms): a range after it copies nothing.
        vm.ToMeasure = 3;
        Assert.False(vm.CanApply);
        vm.FromMeasure = 1;
        Assert.True(vm.CanApply);

        vm.ApplyCommand.Execute(null);
        var options = Assert.IsType<ArrangementSyncOptions>(Assert.Single(maintenance.Invocations).Args[2]);
        Assert.Equal(ArrangementSyncFeatures.Techniques | ArrangementSyncFeatures.Anchors, options.Features);
        Assert.Null(options.Start);
        Assert.NotNull(options.End);
    }

    [Fact]
    public void Cancel_answers_false()
    {
        var (vm, maintenance) = Open(TwoArrangements(shared: true));

        vm.CancelCommand.Execute(null);

        Assert.False(ChartEditHarness.Answer(vm.Result));
        Assert.Empty(maintenance.Calls);
    }

    [Fact]
    public void Conforms_to_its_contract()
    {
        var (vm, _) = Open(TwoArrangements(shared: true));
        Assert.Empty(ContractConformanceTests.Violations(typeof(IArrangementSyncScreen), vm));
    }
}
