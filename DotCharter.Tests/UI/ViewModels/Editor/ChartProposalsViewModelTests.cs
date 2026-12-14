using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Presentation.Screens.Editor.Inspector;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Tones;
using DotCharter.Tests.Presentation.Dialogs;
using DotCharter.Tests.Services.Editing.Proposals;
using DotCharter.Tone.Diagnostics;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     #1125: the Issues tab's "AI proposals" block over the real <see cref="ChartProposalHost" />: it lists the held
///     and stale proposals, Apply writes one undo step that Undo takes back, Reject leaves the chart alone, a
///     proposal the charter edited under turns stale and offers Reject only, and a proposal that arrives on
///     another thread is listed on the UI thread.
/// </summary>
public sealed class ChartProposalsViewModelTests
{
    private static readonly int[] PowerCBarre = [-1, 1, 3, 3, -1, -1];

    private readonly ChartProposalFixture _f = new();
    private readonly ChartEditHarness _editor = new();
    private readonly ProjectState _state = new();

    public ChartProposalsViewModelTests() => _state.ActiveProject = _f.Project;

    [Fact]
    public void NothingWaiting_TheBlockIsEmpty()
    {
        var vm = New();

        Assert.False(vm.HasRows);
        Assert.Empty(vm.Rows);
    }

    [Fact]
    public void AHeldProposal_IsListed_WithItsClientKindMeasuresAndCount_AndTheStatusBarSaysSo()
    {
        var vm = New();

        ProposeFingering();

        var row = Assert.Single(vm.Rows);
        Assert.True(vm.HasRows);
        Assert.Equal(ChartProposalFixture.Client, row.Source);
        Assert.Equal("fingering", row.KindText);
        Assert.Equal("m. 3", row.SpanText);
        Assert.Equal("1 change", row.ChangesText);
        Assert.True(row.CanApply);
        Assert.Equal("AI proposals (1)", vm.Title);
        Assert.Equal("Test client proposed fingering for m. 3", _state.MainDisplayMessage);
    }

    [Fact]
    public void ASpanEndingOnABarLine_CountsOnlyTheMeasuresItCovers()
    {
        var vm = New();

        Held(_f.Host.Propose(_f.Project, _f.Anchors(8, 16, new ProposalAnchor(ChartProposalFixture.At(8), 3, 5))));

        Assert.Equal("m. 3–4", Assert.Single(vm.Rows).SpanText);
    }

    [Fact]
    public void Apply_WritesOneUndoStep_AndUndoBringsTheChartBack()
    {
        var vm = New();
        var before = _f.Snapshot();
        ProposeFingering();

        vm.ApplyCommand.Execute(vm.Rows.Single());

        Assert.NotEqual(before, _f.Snapshot());
        Assert.Single(_f.History.GetUndoSteps());
        Assert.False(vm.HasRows);
        Assert.Equal("Applied the AI proposal. Ctrl+Z undoes it.", _state.MainDisplayMessage);

        _f.History.Undo();

        Assert.Equal(before, _f.Snapshot());
    }

    [Fact]
    public void ApplyAll_ShowsForTwoWaiting_AppliesBothAsTheirOwnUndoSteps_AndSaysHowMany()
    {
        var vm = New();
        Assert.False(vm.CanApplyAll);
        ProposeFingering();
        Assert.False(vm.CanApplyAll);
        Held(_f.Host.Propose(_f.Project, _f.Request(ChartProposalKind.ChordNames) with { Chords = [_f.Chord(24, name: "Em")] }));
        Assert.True(vm.CanApplyAll);

        vm.ApplyAllCommand.Execute(null);

        Assert.False(vm.HasRows);
        Assert.Equal(2, _f.History.GetUndoSteps().Count);
        Assert.Equal("AI proposals applied: 2. Ctrl+Z undoes them one at a time.", _state.MainDisplayMessage);
    }

    [Fact]
    public void ApplyAll_StopsAtTheFirstThatNoLongerFits_AndNamesIt()
    {
        var vm = New();
        ProposeFingering();
        Held(_f.Host.Propose(_f.Project, _f.Request(ChartProposalKind.ChordNames) with { Chords = [_f.Chord(24, name: "Em")] }));
        var summary = vm.Rows[0].Summary;
        _f.ChordAt(8).TemplateId = ChartProposalFixture.PowerG;

        vm.ApplyAllCommand.Execute(null);

        Assert.Empty(_f.History.GetUndoSteps());
        Assert.Equal(2, vm.Rows.Count);
        Assert.True(vm.Rows[0].IsStale);
        Assert.False(vm.Rows[1].IsStale);
        Assert.Equal($"AI proposals applied: 0. Stopped at this one, which did not go in: {summary}", _state.MainDisplayMessage);
    }

    [Fact]
    public void Reject_DropsTheRow_AndLeavesTheChartAlone()
    {
        var vm = New();
        var before = _f.Snapshot();
        var proposal = ProposeFingering();

        vm.RejectCommand.Execute(vm.Rows.Single());

        Assert.False(vm.HasRows);
        Assert.Equal(before, _f.Snapshot());
        Assert.Empty(_f.History.GetUndoSteps());
        Assert.Equal(ChartProposalStatus.Rejected, _f.Host.List().Single(p => p.Id == proposal.Id).Status);
    }

    [Fact]
    public void AnEditUnderTheProposal_MakesItStale_ApplyWritesNothing_AndOnlyRejectIsOffered()
    {
        var vm = New();
        ProposeFingering();
        _f.ChordAt(8).TemplateId = ChartProposalFixture.PowerG;
        var edited = _f.Snapshot();

        vm.ApplyCommand.Execute(vm.Rows.Single());

        var row = Assert.Single(vm.Rows);
        Assert.True(row.IsStale);
        Assert.False(row.CanApply);
        Assert.Equal("Out of date: you edited this part of the chart since.", row.StaleText);
        Assert.Equal(edited, _f.Snapshot());
        Assert.Empty(_f.History.GetUndoSteps());
        Assert.Equal("The chart changed under this proposal, so nothing was applied.", _state.MainDisplayMessage);

        vm.ApplyCommand.Execute(row);
        Assert.Equal(edited, _f.Snapshot());

        vm.RejectCommand.Execute(row);
        Assert.False(vm.HasRows);
    }

    [Fact]
    public void AFingeringRow_NamesTheMeasuresOfItsOwnChords_NotTheAnchorSpan()
    {
        var vm = New();

        Held(_f.Host.Propose(_f.Project, _f.Request(ChartProposalKind.Fingering) with
        {
            Chords = [_f.Chord(8, PowerCBarre), _f.Chord(12, PowerCBarre)]
        }));

        // Chords at beats 8 and 12 sit in m. 3 and m. 4 (the last one right on a bar line); the anchors reach beat 16.
        var row = Assert.Single(vm.Rows);
        Assert.Equal("m. 3–4", row.SpanText);
        Assert.Equal(ChartProposalFixture.At(8), row.Proposal.Start);
        Assert.Equal(ChartProposalFixture.At(12), row.Proposal.End);
        Assert.Equal(ChartProposalFixture.At(16), row.Proposal.SoundPlan!.End);
    }

    [Fact]
    public void AnEditUnderTheProposal_MarksTheRowOutOfDate_AtOnce_AndUndoMakesItCurrentAgain()
    {
        var ui = new QueuedUiDispatcher();
        var vm = New(ui);
        ProposeFingering();
        ui.RunPending();
        var chord = _f.ChordAt(8);
        var edit = new ChangeTemplateAction(chord, ChartProposalFixture.PowerC, ChartProposalFixture.PowerG);

        _f.History.Do(edit);
        _f.History.Do(new ChangeTemplateAction(_f.ChordAt(12), ChartProposalFixture.PowerC, ChartProposalFixture.PowerG));
        ui.RunPending();

        Assert.True(vm.Rows.Single().IsStale);
        Assert.False(vm.Rows.Single().CanApply);
        Assert.Equal("Out of date: you edited this part of the chart since.", vm.Rows.Single().StaleText);

        _f.History.Undo();
        _f.History.Undo();
        ui.RunPending();

        Assert.False(vm.Rows.Single().IsStale);
        Assert.True(vm.Rows.Single().CanApply);
    }

    [Fact]
    public void WhileNothingWaits_AnEditQueuesNoRecheck()
    {
        var ui = new QueuedUiDispatcher();
        _ = New(ui);

        _f.History.Do(new ChangeTemplateAction(_f.ChordAt(8), ChartProposalFixture.PowerC, ChartProposalFixture.PowerG));

        Assert.Equal(0, ui.PendingCount);
    }

    [Fact]
    public void Review_MarksWhatTheProposalChanges_AndRejectClearsTheMarks()
    {
        var vm = New();
        ProposeFingering();

        vm.ReviewCommand.Execute(vm.Rows.Single());

        Assert.Contains(_f.ChordAt(8), _editor.Editor.UseHighlight.Chords);

        vm.RejectCommand.Execute(vm.Rows.Single());

        Assert.True(_editor.Editor.UseHighlight.IsEmpty);
    }

    [Fact]
    public void AProposalFromAnotherThread_IsListedOnlyOnTheUiThread()
    {
        var ui = new QueuedUiDispatcher();
        var vm = New(ui);

        ProposeFingering();

        Assert.False(vm.HasRows);
        ui.RunPending();
        Assert.Single(vm.Rows);
    }

    [Fact]
    public void AToneProposal_IsARow_ThatSaysWhatChanges_AndAClickMovesNothing()
    {
        var vm = New();
        ProposeFingering();
        vm.ReviewCommand.Execute(vm.Rows.Single());
        ProposeToneEdit();

        var row = vm.Rows[1];
        Assert.Equal("Tone · crunch · 2 changes", row.Summary);
        Assert.Contains("Volume: -12 dB → -9 dB", string.Join(Environment.NewLine, row.Changes.Select(c => c.Text)), StringComparison.Ordinal);
        Assert.Contains("→", row.Tip, StringComparison.Ordinal);
        Assert.Equal("Test client proposed a change to the tone crunch", _state.MainDisplayMessage);
        var arrangement = _state.ActiveArrangement;

        vm.ReviewCommand.Execute(row);

        Assert.True(_editor.Editor.UseHighlight.IsEmpty);
        Assert.Same(arrangement, _state.ActiveArrangement);
        Assert.Equal(0, vm.Rows[1].Proposal.Start.BeatId);
    }

    [Fact]
    public void AChartStepsProposal_IsARow_ThatSpellsOutItsSteps_AndAProjectEditMarksItOutOfDate()
    {
        var vm = New();
        var bass = new Arrangement { Name = "Bass", Tuning = ["E", "A", "D", "G"] };
        var level = new ChartLevel();
        for (var beat = 16; beat < 32; beat += 2) level.Notes.Add(new GuitarNote { Position = ChartProposalFixture.At(beat), StringIndex = 0, Fret = 3 });
        level.Anchors.Add(new FretAnchor(ChartProposalFixture.At(0), 1, 4));
        level.Anchors.Add(new FretAnchor(ChartProposalFixture.At(16), 1, 4));
        bass.Levels.Add(level);
        _f.Project.Arrangements.Add(bass);
        Held(_f.Host.Propose(_f.Project, new ChartProposalRequest(ChartProposalFixture.Client, ChartProposalKind.Operations, -1, "",
            _f.Project.GetRevision())
        {
            Operations = [new CopyStructureStep(new ChartArrangementTarget(0, "Lead"), new ChartArrangementTarget(1, "Bass"))]
        }));
        var arrangement = _state.ActiveArrangement;

        var row = Assert.Single(vm.Rows);
        Assert.Equal("chart steps · 1 change", row.Summary);
        Assert.Equal("Copy sections and phrases from Lead to Bass", string.Join(Environment.NewLine, row.Changes.Select(c => c.Text)));
        Assert.Equal("1. Copy sections and phrases from Lead to Bass", row.Tip);
        Assert.Equal("Test client proposed chart steps", _state.MainDisplayMessage);
        vm.ReviewCommand.Execute(row);
        Assert.Same(arrangement, _state.ActiveArrangement);

        _f.Project.MarkEdited();
        vm.Refresh();

        Assert.Equal(FakeLocalization.English()["Proposals_Stale_ProjectChanged"], vm.Rows.Single().StaleText);
        Assert.False(vm.Rows.Single().CanApply);
    }

    [Fact]
    public void AToneChangedUnderItsProposal_MarksTheRowOutOfDate_AtOnce_AndUndoMakesItCurrentAgain()
    {
        var ui = new QueuedUiDispatcher();
        var vm = New(ui);
        ProposeToneEdit();
        ui.RunPending();
        Assert.Null(vm.Rows.Single().StaleText);
        var tone = _f.Project.ToneDefinitions[0];

        _f.History.Do(new UpsertToneDefinitionAction(_f.Project, tone.Key,
            new ToneDefinition { Key = tone.Key, Name = tone.Name + " 2", Json = tone.Json }));
        ui.RunPending();

        Assert.Equal(FakeLocalization.English()["Proposals_Stale_ToneChanged"], vm.Rows.Single().StaleText);
        Assert.False(vm.Rows.Single().CanApply);

        _f.History.Undo();
        ui.RunPending();

        Assert.Null(vm.Rows.Single().StaleText);
        Assert.True(vm.Rows.Single().CanApply);
    }

    [Fact]
    public void WhileTheToneDesignerIsOpen_ATonesApplyIsRefused_AndTheProposalKeepsWaiting()
    {
        var vm = New();
        ProposeToneEdit();
        var before = _f.Project.ToneDefinitions[0].Json;
        _dialogs.Raise(typeof(IToneDesignerScreen), true);

        vm.ApplyCommand.Execute(vm.Rows.Single());

        Assert.Equal(before, _f.Project.ToneDefinitions[0].Json);
        Assert.Empty(_f.History.GetUndoSteps());
        Assert.True(vm.Rows.Single().CanApply);
        Assert.Equal("Close the Tone designer first. The proposal keeps waiting.", _state.MainDisplayMessage);

        _dialogs.Raise(typeof(IToneDesignerScreen), false);
        vm.ApplyCommand.Execute(vm.Rows.Single());

        Assert.NotEqual(before, _f.Project.ToneDefinitions[0].Json);
        Assert.Single(_f.History.GetUndoSteps());
    }

    [Fact]
    public async Task AnAddSilenceRow_SaysTheAudioWillBeRePadded_AndApplyRunsThePadding_WhichCanFailWithoutChangingAnything()
    {
        var padding = new FailingPadding();
        var vm = New(padding: padding);
        var request = new ChartProposalRequest(ChartProposalFixture.Client, ChartProposalKind.Operations, -1, "", _f.Project.GetRevision())
        {
            Operations = [new AddSilenceStep(11, AtStart: true)]
        };
        Held(_f.Host.Propose(_f.Project, request));
        var row = vm.Rows.Single();
        _state.MainDisplayMessage = "padding failed: no ffmpeg";

        await vm.ApplyCommand.ExecuteAsync(row);

        Assert.Contains("Add 11 s of silence at the start (the audio and stems will be re-padded", string.Join(Environment.NewLine, row.Changes.Select(c => c.Text)), StringComparison.Ordinal);
        Assert.Equal([11.0], padding.Calls);
        // The padding's own failure line stays; nothing was written and the proposal still waits.
        Assert.Equal("padding failed: no ffmpeg", _state.MainDisplayMessage);
        Assert.Empty(_f.History.GetUndoSteps());
        Assert.False(vm.Rows.Single().IsStale);
    }

    private sealed class FailingPadding : DotCharter.Services.Editing.Maintenance.IProjectSilencePadding
    {
        public List<double> Calls { get; } = [];

        public Task<DotCharter.Services.Editing.CommandResult> AddSilenceAsync(double seconds, bool atStart)
        {
            Calls.Add(seconds);
            return Task.FromResult(DotCharter.Services.Editing.CommandResult.Failed("Status_AddSilenceFailed_NoFfmpeg"));
        }
    }

    /// <summary>#1445: Dismiss hides an applied row from the block only; the host still reports the proposal.</summary>
    [Fact]
    public void Dismiss_HidesAnAppliedRow_ButTheHostKeepsTheProposal()
    {
        var vm = New();
        var applied = ApplySteps(vm, 24);
        var row = Assert.Single(vm.Rows);
        Assert.True(row is { IsApplied: true, CanRevert: true });
        Assert.True(vm.HasFinished);

        vm.DismissCommand.Execute(row);

        Assert.Empty(vm.Rows);
        Assert.False(vm.HasRows);
        Assert.False(vm.HasFinished);
        Assert.Equal(ChartProposalStatus.Applied, _f.Host.List().Single(p => p.Id == applied.Id).Status);
    }

    /// <summary>#1445: a waiting row cannot be dismissed; it has Reject.</summary>
    [Fact]
    public void Dismiss_LeavesAWaitingRowAlone()
    {
        var vm = New();
        ProposeFingering();

        vm.DismissCommand.Execute(vm.Rows.Single());

        Assert.Single(vm.Rows);
    }

    /// <summary>
    ///     #1445: an applied proposal whose places were edited since folds away behind the footer line, which shows it on
    ///     request; an undo that makes it revertable again brings it back as a row.
    /// </summary>
    [Fact]
    public void AnAppliedRowThatCanNoLongerBeReverted_FoldsAway_ShowsOnRequest_AndComesBackWhenUndoMakesItRevertable()
    {
        var ui = new QueuedUiDispatcher();
        var vm = New(ui);
        ApplySteps(vm, 24);
        ui.RunPending();
        Assert.True(vm.Rows.Single().CanRevert);

        _f.History.Do(new RemoveEventsAction(_f.Arrangement));
        ui.RunPending();

        Assert.Empty(vm.Rows);
        Assert.False(vm.HasRows);
        Assert.True(vm.HasEditedSince);
        Assert.True(vm.HasFinished);
        Assert.Equal("Show 1 that can no longer be reverted", vm.EditedSinceText);

        vm.ToggleEditedSinceCommand.Execute(null);

        var row = Assert.Single(vm.Rows);
        Assert.False(row.CanRevert);
        Assert.Equal("Hide the ones that can no longer be reverted", vm.EditedSinceText);
        vm.ToggleEditedSinceCommand.Execute(null);
        Assert.Empty(vm.Rows);

        _f.History.Undo();
        ui.RunPending();

        Assert.True(vm.Rows.Single().CanRevert);
        Assert.False(vm.HasEditedSince);
    }

    /// <summary>#1445: "Clear finished" hides every applied proposal, the folded-away ones too, and leaves the waiting ones.</summary>
    [Fact]
    public void ClearFinished_HidesEveryAppliedRow_FoldedOnesToo_AndKeepsTheWaitingOnes()
    {
        var vm = New();
        ApplySteps(vm, 24);
        _f.History.Do(new RemoveEventsAction(_f.Arrangement));
        vm.Refresh();
        ApplySteps(vm, 26);
        ProposeFingering();
        Assert.Equal(2, vm.Rows.Count);
        Assert.True(vm.HasEditedSince);

        vm.ClearFinishedCommand.Execute(null);

        var row = Assert.Single(vm.Rows);
        Assert.True(row.IsWaiting);
        Assert.False(vm.HasFinished);
        Assert.False(vm.HasEditedSince);
        Assert.Equal(2, _f.Host.List().Count(p => p.Status == ChartProposalStatus.Applied));
    }

    /// <summary>#1445: the block folds to its heading, and a proposal that arrives opens it again.</summary>
    [Fact]
    public void TheBlockFolds_AndANewProposalOpensItAgain()
    {
        var vm = New();
        ApplySteps(vm, 24);
        Assert.True(vm.IsExpanded);

        vm.ToggleExpandedCommand.Execute(null);
        Assert.False(vm.IsExpanded);
        Assert.True(vm.HasRows);

        ProposeFingering();

        Assert.True(vm.IsExpanded);
    }

    // A chart-steps proposal that adds one event at the beat, applied through the block.
    private ChartProposal ApplySteps(ChartProposalsViewModel vm, int beat)
    {
        var proposal = Held(_f.Host.Propose(_f.Project, new ChartProposalRequest(ChartProposalFixture.Client, ChartProposalKind.Operations, -1, "",
            _f.Project.GetRevision())
        {
            Operations = [new AddEventStep(new ChartArrangementTarget(0, _f.Arrangement.Name), ChartProposalFixture.At(beat), ["E3"])]
        }));
        vm.Refresh();
        vm.ApplyCommand.Execute(vm.Rows.Single(r => r.Proposal.Id == proposal.Id));
        vm.Refresh();
        return proposal;
    }

    private sealed class RemoveEventsAction(Arrangement arrangement) : IChartAction
    {
        private List<EventPoint> _removed = [];

        public void Execute()
        {
            _removed = [.. arrangement.EventPoints];
            arrangement.EventPoints.Clear();
        }

        public void Undo()
        {
            foreach (var point in _removed) arrangement.EventPoints.Add(point);
        }
    }

    private readonly DialogEvents _dialogs = new();

    /// <summary>#1807: the first waiting row is selected, its detail sums the changes up by kind and measure, and a line goes to its measure.</summary>
    [Fact]
    public void TheFirstWaitingRow_IsSelected_AndALineOfItsDetailGoesToItsMeasure()
    {
        var vm = New();
        var lead = new ChartArrangementTarget(0, _f.Arrangement.Name);
        Held(_f.Host.Propose(_f.Project, new ChartProposalRequest(ChartProposalFixture.Client, ChartProposalKind.Operations, -1, "", _f.Project.GetRevision())
        {
            Operations = [new AddEventStep(lead, ChartProposalFixture.At(4), ["E3"]), new AddEventStep(lead, ChartProposalFixture.At(12), ["B0"])]
        }));

        var row = Assert.Single(vm.Rows);
        Assert.Same(row, vm.SelectedRow);
        Assert.True(row.IsSelected);
        Assert.Equal(new ProposalAuthor(ChartProposalFixture.Client, false), row.Author);
        Assert.Equal(["Events: 2 changes in m. 2–4"], row.Groups.Select(g => g.Text));
        Assert.Equal("Show all 2 changes", row.ShowAllText);
        Assert.True(row.TakesReason);
        Assert.False(vm.ShowAllChanges);

        vm.ToggleAllChangesCommand.Execute(null);
        Assert.True(vm.IsChoosingSteps);
        vm.JumpCommand.Execute(row.Changes[1]);
        Assert.Equal(_f.Project.Beats[12].Time, _editor.State.CurrentTimeMs, 1);

        vm.RejectCommand.Execute(row);
        Assert.Null(vm.SelectedRow);
    }

    private ChartProposalsViewModel New(IUiDispatcher? ui = null,
        DotCharter.Services.Editing.Maintenance.IProjectSilencePadding? padding = null, IProjectMediaCommands? media = null) =>
        new(_f.Host, _state, _editor.Editor, _f.History, FakeLocalization.English(), ui ?? new TestUiDispatcher(), _dialogs,
            padding ?? RecordingProxy.Create<DotCharter.Services.Editing.Maintenance.IProjectSilencePadding>().Proxy,
            media ?? RecordingProxy.Create<IProjectMediaCommands>().Proxy);

    private void ProposeToneEdit()
    {
        var tone = ToneProposalFixture.AddTone(_f.Project, "crunch");
        Held(_f.Host.Propose(_f.Project, ToneProposalFixture.Edit(tone) with
        {
            Tone = new ToneProposalRequest(tone.Key)
            {
                Revision = ToneRevisions.Of(tone), VolumeDb = -9, Gear = [new ToneGearProposal("Amp", Knobs: [ToneProposalFixture.OtherAmpKnob(tone)])]
            }
        }));
    }

    private ChartProposal ProposeFingering() =>
        Held(_f.Host.Propose(_f.Project, _f.Request(ChartProposalKind.Fingering) with { Chords = [_f.Chord(8, PowerCBarre)] }));

    private static ChartProposal Held(ChartProposalVerdict verdict)
    {
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(r => $"{r.Code}: {r.Reason}")));
        return verdict.Proposal!;
    }

    /// <summary>Only the open and close events of the dialogs.</summary>
    private sealed class DialogEvents : IDialogs
    {
        public bool HasOpenDialog => false;
        public event EventHandler<DialogChange>? Changed;

        public void Raise(Type contract, bool isOpen) => Changed?.Invoke(this, new DialogChange(contract, contract.Name, isOpen));

        public Task<TResult?> ShowAsync<TContract, TResult>(Action<TContract>? init = null) where TContract : class, IDialogScreen<TResult> =>
            Task.FromResult<TResult?>(default);

        public Task<bool> MessageAsync(string title, string message, bool isConfirmation = false) => Task.FromResult(false);
        public bool CloseTop() => false;
    }

    private sealed class ChangeTemplateAction(Chord chord, int from, int to) : IChartAction
    {
        public void Execute() => chord.TemplateId = to;
        public void Undo() => chord.TemplateId = from;
    }

    /// <summary>A dispatcher whose caller is never the UI thread: posts wait until <see cref="RunPending" />.</summary>
    private sealed class QueuedUiDispatcher : IUiDispatcher
    {
        private readonly Queue<Action> _pending = new();

        public int PendingCount => _pending.Count;

        public bool CheckAccess() => false;
        public void Post(Action action) => _pending.Enqueue(action);
        public void PostNormal(Action action) => _pending.Enqueue(action);

        public Task InvokeAsync(Action action)
        {
            action();
            return Task.CompletedTask;
        }

        public Task<T> InvokeAsync<T>(Func<T> func) => Task.FromResult(func());
        public Task<T> InvokeAsync<T>(Func<Task<T>> func) => func();
        public IDisposable SchedulePeriodic(TimeSpan period, Action tick) => new Inert();

        public void RunPending()
        {
            while (_pending.TryDequeue(out var action)) action();
        }

        private sealed class Inert : IDisposable
        {
            public void Dispose() { }
        }
    }
}
