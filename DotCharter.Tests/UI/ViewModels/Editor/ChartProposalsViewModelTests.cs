using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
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
        Assert.Contains("Volume: -12 dB → -9 dB", row.DetailText, StringComparison.Ordinal);
        Assert.Contains("→", row.Tip, StringComparison.Ordinal);
        Assert.Equal("Test client proposed a change to the tone crunch", _state.MainDisplayMessage);
        var arrangement = _state.ActiveArrangement;

        vm.ReviewCommand.Execute(row);

        Assert.True(_editor.Editor.UseHighlight.IsEmpty);
        Assert.Same(arrangement, _state.ActiveArrangement);
        Assert.Equal(0, vm.Rows[1].Proposal.Start.BeatId);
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

    private readonly DialogEvents _dialogs = new();

    private ChartProposalsViewModel New(IUiDispatcher? ui = null) =>
        new(_f.Host, _state, _editor.Editor, _f.History, FakeLocalization.English(), ui ?? new TestUiDispatcher(), _dialogs);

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
