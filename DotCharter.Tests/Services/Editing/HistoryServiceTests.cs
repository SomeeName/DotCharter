using DotCharter.Services.Editing;

namespace DotCharter.Tests.Services.Editing;

public class HistoryServiceTests
{
    [Fact]
    public void Do_ExecutesAction_PushesToUndoStack_FiresEvent()
    {
        var svc = new HistoryService(new FakeAppLogger());
        var action = new RecordingAction();
        var eventCount = 0;
        svc.HistoryChanged += () => eventCount++;

        var result = svc.Do(action);

        Assert.True(result);
        Assert.Equal(1, action.ExecuteCount);
        Assert.Equal(1, eventCount);
    }

    [Fact]
    public void Do_WithNoEffect_Skips()
    {
        var svc = new HistoryService(new FakeAppLogger());
        var action = new RecordingAction { HasEffect = false };

        var result = svc.Do(action);

        Assert.False(result);
        Assert.Equal(0, action.ExecuteCount);
    }

    [Fact]
    public void UndoThenRedo_RestoresState()
    {
        var svc = new HistoryService(new FakeAppLogger());
        var action = new RecordingAction();

        svc.Do(action);
        svc.Undo();
        Assert.Equal(1, action.UndoCount);

        svc.Redo();
        Assert.Equal(2, action.ExecuteCount);
    }

    [Fact]
    public void Undo_OnEmptyStack_IsSafe()
    {
        var svc = new HistoryService(new FakeAppLogger());
        svc.Undo(); // should not throw
    }

    [Fact]
    public void PushAction_CapsUndoStackAt500()
    {
        var svc = new HistoryService(new FakeAppLogger());
        for (var i = 0; i < 600; i++) svc.PushAction(new RecordingAction());

        // We can't observe count directly, but Undo should still work for at most 500 steps.
        // Drain the stack by undoing until events stop firing.
        var undoCount = 0;

        void Handler() => undoCount++;

        svc.HistoryChanged += Handler;

        for (var i = 0; i < 600; i++) svc.Undo();

        svc.HistoryChanged -= Handler;
        Assert.InRange(undoCount, 1, 500);
    }

    [Fact]
    public void Clear_EmptiesBothStacks_AndLogs()
    {
        var logger = new FakeAppLogger();
        var svc = new HistoryService(logger);
        svc.Do(new RecordingAction());

        svc.Clear();

        Assert.True(logger.HasEntryContaining("INFO", "History cleared"));
        // After clear, undo should be a no-op (no crash, no new events beyond Clear's).
        svc.Undo();
    }

    // ---- Tree (branching) semantics -------------------------------------

    [Fact]
    public void UndoThenNewEdit_CreatesSiblingBranch_PreservesOldTail()
    {
        var svc = new HistoryService(new FakeAppLogger());
        var a = new RecordingAction();
        var b = new RecordingAction();
        var c = new RecordingAction();

        svc.Do(a);
        var idA = svc.CurrentNodeId;
        svc.Do(b);
        var idB = svc.CurrentNodeId;
        svc.Undo();
        svc.Do(c); // previously this discarded b; now it must branch
        var idC = svc.CurrentNodeId;

        var tree = svc.GetTree();
        Assert.Equal(4, tree.Count); // root + a + b + c
        Assert.Contains(tree, n => n.Id == idB); // old tail preserved
        Assert.Equal(idA, tree.Single(n => n.Id == idB).ParentId);
        Assert.Equal(idA, tree.Single(n => n.Id == idC).ParentId);
        Assert.Equal(idC, tree.Single(n => n.IsCurrent).Id);
        Assert.False(tree.Single(n => n.Id == idB).IsOnCurrentPath);
        Assert.True(tree.Single(n => n.Id == idC).IsOnCurrentPath);
        Assert.True(tree.Single(n => n.Id == idA).IsOnCurrentPath);
    }

    [Fact]
    public void Redo_AtFork_FollowsMostRecentBranch()
    {
        var svc = new HistoryService(new FakeAppLogger());
        var b = new RecordingAction();
        var c = new RecordingAction();

        svc.Do(new RecordingAction()); // a
        svc.Do(b);
        svc.Undo();
        svc.Do(c); // newest branch at the fork
        var idC = svc.CurrentNodeId;
        svc.Undo(); // back to a

        svc.Redo();

        Assert.Equal(idC, svc.CurrentNodeId); // followed c, not b
        Assert.Equal(2, c.ExecuteCount);
        Assert.Equal(1, b.ExecuteCount); // b untouched
    }

    [Fact]
    public void UndoRedo_StayLinearAlongCurrentPath()
    {
        var svc = new HistoryService(new FakeAppLogger());
        var a = new RecordingAction();
        var b = new RecordingAction();

        svc.Do(a);
        svc.Do(b);
        var idB = svc.CurrentNodeId;
        svc.Undo();
        svc.Undo();
        Assert.False(svc.CanUndo);

        svc.Redo();
        svc.Redo();

        Assert.Equal(idB, svc.CurrentNodeId);
        Assert.Equal(2, a.ExecuteCount);
        Assert.Equal(2, b.ExecuteCount);
        Assert.False(svc.CanRedo);
    }

    [Fact]
    public void NavigateTo_CrossBranch_WalksViaCommonAncestor()
    {
        var svc = new HistoryService(new FakeAppLogger());
        var a = new RecordingAction();
        var b = new RecordingAction();
        var c = new RecordingAction();

        svc.Do(a);
        svc.Do(b);
        var idB = svc.CurrentNodeId;
        svc.Undo();
        svc.Do(c); // current = c, sibling of b under a

        Assert.True(svc.NavigateTo(idB));

        Assert.Equal(idB, svc.CurrentNodeId);
        Assert.Equal(1, c.UndoCount); // stepped back over c
        Assert.Equal(2, b.ExecuteCount); // replayed b
        Assert.Equal(1, a.ExecuteCount); // common ancestor untouched
        Assert.Equal(0, a.UndoCount);
    }

    [Fact]
    public void NavigateTo_AncestorAndBack_ReplaysExactly()
    {
        var svc = new HistoryService(new FakeAppLogger());
        var b = new RecordingAction();
        var c = new RecordingAction();

        svc.Do(new RecordingAction()); // a
        var idA = svc.CurrentNodeId;
        svc.Do(b);
        svc.Do(c);
        var idC = svc.CurrentNodeId;

        Assert.True(svc.NavigateTo(idA));
        Assert.Equal(idA, svc.CurrentNodeId);
        Assert.Equal(1, b.UndoCount);
        Assert.Equal(1, c.UndoCount);

        Assert.True(svc.NavigateTo(idC));
        Assert.Equal(idC, svc.CurrentNodeId);
        Assert.Equal(2, b.ExecuteCount);
        Assert.Equal(2, c.ExecuteCount);
    }

    [Fact]
    public void NavigateTo_CurrentNode_IsNoOp()
    {
        var svc = new HistoryService(new FakeAppLogger());
        var a = new RecordingAction();
        svc.Do(a);

        Assert.True(svc.NavigateTo(svc.CurrentNodeId));
        Assert.Equal(1, a.ExecuteCount);
        Assert.Equal(0, a.UndoCount);
    }

    [Fact]
    public void NavigateTo_UnknownId_ReturnsFalse_ChangesNothing()
    {
        var svc = new HistoryService(new FakeAppLogger());
        var a = new RecordingAction();
        svc.Do(a);
        var current = svc.CurrentNodeId;

        Assert.False(svc.NavigateTo(9999));
        Assert.Equal(current, svc.CurrentNodeId);
        Assert.Equal(1, a.ExecuteCount);
        Assert.Equal(0, a.UndoCount);
    }

    [Fact]
    public void FocusRequested_RaisedOnUndoAndRedo_WithTaggedArrangement()
    {
        var scope = new FakeEditingScope { Arrangement = new Arrangement() };
        var svc = new HistoryService(new FakeAppLogger(), scope);
        svc.Do(new RecordingAction());

        var raised = new List<Arrangement?>();
        svc.FocusRequested += t => raised.Add(t);

        svc.Undo();
        svc.Redo();

        Assert.Equal(2, raised.Count);
        Assert.Same(scope.Arrangement, raised[0]);
        Assert.Same(scope.Arrangement, raised[1]);
    }

    // ---- Memory bounding (configurable budget, prune-based) -------------

    [Fact]
    public void Budget_PrunesColdestOffPathBranchFirst()
    {
        var svc = new HistoryService(new FakeAppLogger(), maxNodes: 3);
        var a = new RecordingAction();
        var b = new RecordingAction();
        var c = new RecordingAction();
        var d = new RecordingAction();

        svc.Do(a);
        var idA = svc.CurrentNodeId;
        svc.Do(b);
        var idB = svc.CurrentNodeId;
        svc.Undo();
        svc.Do(c); // 3 nodes: a -> {b, c}; budget not exceeded yet
        var idC = svc.CurrentNodeId;
        svc.Do(d); // 4th node: the cold off-path leaf (b) must be pruned

        var tree = svc.GetTree();
        Assert.DoesNotContain(tree, n => n.Id == idB);
        Assert.Equal(4, tree.Count); // root + a + c + d
        Assert.Contains(tree, n => n.Id == idA);
        Assert.Contains(tree, n => n.Id == idC);

        // Pruning must not run any Do/Undo on the affected actions.
        Assert.Equal(1, b.ExecuteCount);
        Assert.Equal(1, b.UndoCount);

        // A pruned node can no longer be navigated to.
        Assert.False(svc.NavigateTo(idB));

        // The current path is fully intact: d, c, a undo in order.
        svc.Undo();
        svc.Undo();
        svc.Undo();
        Assert.False(svc.CanUndo);
        Assert.Equal(1, d.UndoCount);
        Assert.Equal(1, c.UndoCount);
        Assert.Equal(1, a.UndoCount);
    }

    [Fact]
    public void Budget_LinearChain_CollapsesOldestIntoRoot()
    {
        var svc = new HistoryService(new FakeAppLogger(), maxNodes: 2);
        var a = new RecordingAction();
        var b = new RecordingAction();
        var c = new RecordingAction();

        svc.Do(a);
        svc.Do(b);
        svc.Do(c); // over budget; a collapses into the root sentinel

        var tree = svc.GetTree();
        Assert.Equal(3, tree.Count); // a (as root) + b + c
        Assert.Single(tree, n => n.ParentId == null); // exactly one root

        // Only b and c stay undoable; a's state is the oldest retained one.
        svc.Undo();
        svc.Undo();
        Assert.False(svc.CanUndo);
        Assert.Equal(1, c.UndoCount);
        Assert.Equal(1, b.UndoCount);
        Assert.Equal(0, a.UndoCount);

        // And the collapsed chain still redoes cleanly.
        svc.Redo();
        svc.Redo();
        Assert.Equal(2, b.ExecuteCount);
        Assert.Equal(2, c.ExecuteCount);
    }

    [Fact]
    public void Budget_KeepsDeepCurrentPath_OverColdBranches()
    {
        var svc = new HistoryService(new FakeAppLogger(), maxNodes: 4);
        var branch = new RecordingAction();

        svc.Do(new RecordingAction()); // a
        svc.Do(branch); // b
        var idBranch = svc.CurrentNodeId;
        svc.Undo(); // back to a; b becomes a cold branch
        svc.Do(new RecordingAction()); // c
        svc.Do(new RecordingAction()); // d  -> 4 nodes, at budget
        svc.Do(new RecordingAction()); // e  -> over budget: prune b, keep path

        var tree = svc.GetTree();
        Assert.DoesNotContain(tree, n => n.Id == idBranch);
        Assert.Equal(5, tree.Count); // root + a + c + d + e
        Assert.All(tree, n => Assert.True(n.IsOnCurrentPath));
    }

    private sealed class FakeEditingScope : IEditingScope
    {
        public ChartProject? Project { get; init; }
        public Arrangement? Arrangement { get; set; }
        public ChartLevel? Level => null;
        public System.Collections.ObjectModel.ObservableCollection<GuitarNote> Notes { get; } = [];
        public System.Collections.ObjectModel.ObservableCollection<Chord> Chords { get; } = [];
        public System.Collections.ObjectModel.ObservableCollection<HandShape> HandShapes { get; } = [];
        public System.Collections.ObjectModel.ObservableCollection<FretAnchor> Anchors { get; } = [];
        public System.Collections.ObjectModel.ObservableCollection<EventPoint> EventPoints { get; } = [];
        public System.Collections.ObjectModel.ObservableCollection<BeatMarker> Beats { get; } = [];

        public void SetResolver(Func<EditingTarget?> resolver)
        {
        }
    }

    /// <summary>
    ///     A <c>Do</c> asked for while an undo/redo step is being applied (here from the focus request,
    ///     as a selection cleared by it would) is refused by contract: run then, it landed under the node
    ///     being undone and the step moved the history past it, so the chart kept the edit and the
    ///     history lost it. The same request from the change notification is an ordinary new step.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADoDuringAnUndoOrRedoStep_IsRefused_AndTheStepStaysIntact(bool undo)
    {
        var svc = new HistoryService(new FakeAppLogger());
        var edit = new RecordingAction();
        svc.Do(edit);
        if (!undo) svc.Undo();
        var intruder = new RecordingAction();
        var during = new List<bool>();
        bool? refusedDo = null;
        svc.FocusRequested += _ =>
        {
            during.Add(svc.IsApplyingStep);
            refusedDo ??= svc.Do(intruder);
        };
        var after = new List<bool>();
        svc.HistoryChanged += () => after.Add(svc.IsApplyingStep);

        if (undo) svc.Undo();
        else svc.Redo();

        Assert.Equal([true], during);
        Assert.False(refusedDo);
        Assert.Equal(0, intruder.ExecuteCount);
        Assert.Equal([false], after);
        Assert.False(svc.IsApplyingStep);
        Assert.Equal(undo, svc.CanRedo);
        Assert.Equal(!undo, svc.CanUndo);
        Assert.Equal(2, svc.GetTree().Count);
        Assert.True(svc.Do(intruder));
        Assert.Equal(1, intruder.ExecuteCount);
    }

    /// <summary>A step whose apply throws clears the flag (in a <c>finally</c>): the next edit records at once.</summary>
    [Fact]
    public void AStepThatThrows_LeavesIsApplyingStepClear()
    {
        var svc = new HistoryService(new FakeAppLogger());
        var failed = new List<bool>();
        svc.ActionFailed += () => failed.Add(svc.IsApplyingStep);
        svc.Do(new ThrowingUndoAction());

        Assert.Throws<InvalidOperationException>(svc.Undo);

        Assert.Equal([true], failed);
        Assert.False(svc.IsApplyingStep);
        var next = new RecordingAction();
        Assert.True(svc.Do(next));
        Assert.Equal(1, next.ExecuteCount);
    }

    /// <summary>
    ///     A jump to a node on another branch is ONE step for everyone outside the service: every focus
    ///     request of its walk sees a step being applied, a Do from one is refused, and the listeners hear
    ///     one change notification, when the chosen node is current.
    /// </summary>
    [Fact]
    public void AJump_IsOneGuardedStep_WithOneChangeNotification()
    {
        var svc = new HistoryService(new FakeAppLogger());
        svc.Do(new RecordingAction());
        svc.Do(new RecordingAction());
        var target = svc.CurrentNodeId;
        svc.Undo();
        svc.Undo();
        svc.Do(new RecordingAction());
        svc.Do(new RecordingAction());
        var nodes = svc.GetTree().Count;
        var intruder = new RecordingAction();
        var during = new List<bool>();
        var refused = new List<bool>();
        svc.FocusRequested += _ =>
        {
            during.Add(svc.IsApplyingStep);
            refused.Add(!svc.Do(intruder));
        };
        var notified = new List<int>();
        svc.HistoryChanged += () => notified.Add(svc.CurrentNodeId);

        Assert.True(svc.NavigateTo(target));

        Assert.Equal([true, true, true, true], during);
        Assert.Equal([true, true, true, true], refused);
        Assert.Equal(0, intruder.ExecuteCount);
        Assert.Equal([target], notified);
        Assert.Equal(target, svc.CurrentNodeId);
        Assert.Equal(nodes, svc.GetTree().Count);
        Assert.False(svc.IsApplyingStep);
    }

    /// <summary>A direct push (an already-applied action) is refused during a step exactly as a Do is.</summary>
    [Fact]
    public void APushDuringAStep_IsRefused()
    {
        var svc = new HistoryService(new FakeAppLogger());
        svc.Do(new RecordingAction());
        bool? pushed = null;
        svc.FocusRequested += _ => pushed ??= svc.PushAction(new RecordingAction());

        svc.Undo();

        Assert.False(pushed);
        Assert.Equal(2, svc.GetTree().Count);
        Assert.False(svc.CanUndo);
        Assert.True(svc.PushAction(new RecordingAction()));
        Assert.True(svc.CanUndo);
    }

    /// <summary>
    ///     Every outermost step tells its end exactly once, completed or not, after the depth is back to 0:
    ///     an undo, a redo, a jump (once, not per walked step), an apply that throws and a link rebuild
    ///     that throws after the action applied (a group the reconciler cannot read).
    /// </summary>
    [Theory]
    [InlineData("undo", true)]
    [InlineData("redo", true)]
    [InlineData("jump", true)]
    [InlineData("failed apply", false)]
    [InlineData("failed link rebuild", false)]
    public void StepEnded_IsRaisedOnce_OnEveryExit_WithTheStepOver(string step, bool completed)
    {
        var project = new ChartProject();
        var svc = new HistoryService(new FakeAppLogger(), new FakeEditingScope { Project = project });
        svc.Do(new RecordingAction());
        svc.Do(step == "failed apply" ? new ThrowingUndoAction() : new RecordingAction());
        var last = svc.CurrentNodeId;
        if (step == "redo") svc.Undo();
        if (step == "jump")
        {
            svc.Undo();
            svc.Undo();
        }

        if (step == "failed link rebuild") project.LinkGroups.Add(null!);
        var ended = new List<(bool Completed, bool Applying)>();
        svc.StepEnded += c => ended.Add((c, svc.IsApplyingStep));

        var thrown = Record.Exception(() =>
        {
            if (step == "redo") svc.Redo();
            else if (step == "jump") Assert.True(svc.NavigateTo(last));
            else svc.Undo();
        });

        Assert.Equal(completed, thrown == null);
        Assert.Equal([(completed, false)], ended);
        Assert.False(svc.IsApplyingStep);
    }

    /// <summary>A StepEnded listener that throws after a failed step hides nothing: the step's exception surfaces.</summary>
    [Fact]
    public void AThrowingStepEndedListener_AfterAFailedStep_LetsTheStepsOwnExceptionOut()
    {
        var svc = new HistoryService(new FakeAppLogger());
        svc.Do(new ThrowingUndoAction());
        svc.StepEnded += _ => throw new ApplicationException("listener");

        var ex = Assert.Throws<InvalidOperationException>(svc.Undo);

        Assert.Equal("undo failed", ex.Message);
        Assert.False(svc.IsApplyingStep);
        Assert.True(svc.Do(new RecordingAction()));
    }

    /// <summary>
    ///     A jump whose second step throws stops where the walk stopped: one change notification, for
    ///     that node, the step no longer applying, and the next edit records.
    /// </summary>
    [Fact]
    public void AJumpThatThrowsPartway_NotifiesOnceForWhereItStopped()
    {
        var svc = new HistoryService(new FakeAppLogger());
        var root = svc.CurrentNodeId;
        svc.Do(new RecordingAction());
        svc.Do(new ThrowingUndoAction());
        var stuck = svc.CurrentNodeId;
        svc.Do(new RecordingAction());
        var notified = new List<int>();
        svc.HistoryChanged += () => notified.Add(svc.CurrentNodeId);

        Assert.Throws<InvalidOperationException>(() => svc.NavigateTo(root));

        Assert.Equal([stuck], notified);
        Assert.False(svc.IsApplyingStep);
        var next = new RecordingAction();
        Assert.True(svc.Do(next));
        Assert.Equal(1, next.ExecuteCount);
    }

    /// <summary>A change listener that throws while a failed jump notifies does not replace the jump's own exception.</summary>
    [Fact]
    public void AThrowingChangeListener_DuringAFailedJump_LetsTheJumpsOwnExceptionOut()
    {
        var svc = new HistoryService(new FakeAppLogger());
        var root = svc.CurrentNodeId;
        svc.Do(new RecordingAction());
        svc.Do(new ThrowingUndoAction());
        svc.Do(new RecordingAction());
        svc.HistoryChanged += () => throw new ApplicationException("listener");

        var ex = Assert.Throws<InvalidOperationException>(() => svc.NavigateTo(root));

        Assert.Equal("undo failed", ex.Message);
        Assert.False(svc.IsApplyingStep);
    }

    private sealed class ThrowingUndoAction : IChartAction
    {
        public bool HasEffect => true;

        public void Execute()
        {
        }

        public void Undo() => throw new InvalidOperationException("undo failed");
    }

    /// <summary>The toolbar's Undo and Redo lists: each row names the history node a click lands on.
    /// Undo row #N is the state before the Nth newest step, Redo row #N the state after the Nth
    /// next step, and one NavigateTo there is one jump with one notification.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public void StepRows_NameTheNodeAClickLandsOn(int row)
    {
        var svc = new HistoryService(new FakeAppLogger());
        var ids = new List<int> { svc.CurrentNodeId };
        for (var i = 0; i < 5; i++)
        {
            svc.Do(new RecordingAction());
            ids.Add(svc.CurrentNodeId);
        }

        var changed = 0;
        svc.HistoryChanged += () => changed++;

        var undoTarget = svc.GetUndoSteps()[row - 1].JumpTargetId;
        Assert.Equal(ids[5 - row], undoTarget);
        Assert.True(svc.NavigateTo(undoTarget));
        Assert.Equal(1, changed);
        Assert.Equal(row, svc.GetRedoSteps().Count);

        var redoTarget = svc.GetRedoSteps()[row - 1].JumpTargetId;
        Assert.Equal(ids[5], redoTarget);
        Assert.True(svc.NavigateTo(redoTarget));
        Assert.Equal(2, changed);
        Assert.False(svc.CanRedo);
    }

    [Fact]
    public void RedoRows_FollowTheBranchRedoWould()
    {
        var svc = new HistoryService(new FakeAppLogger());
        var older = new RecordingAction();
        var newer = new RecordingAction();
        svc.Do(new RecordingAction());
        svc.Do(older);
        svc.Undo();
        svc.Do(newer); // a second branch after the first step
        var newest = svc.CurrentNodeId;
        svc.Undo();
        svc.Undo();

        Assert.Equal(newest, svc.GetRedoSteps()[1].JumpTargetId);
        Assert.True(svc.NavigateTo(svc.GetRedoSteps()[1].JumpTargetId));
        Assert.Equal(2, newer.ExecuteCount);
        Assert.Equal(1, older.ExecuteCount);
    }

    private sealed class RecordingAction : IChartAction
    {
        public int ExecuteCount;
        public int UndoCount;
        public bool HasEffect { get; init; } = true;

        public void Execute() => ExecuteCount++;

        public void Undo() => UndoCount++;
    }
}
