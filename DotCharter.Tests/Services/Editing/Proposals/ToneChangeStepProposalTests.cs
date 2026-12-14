using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Tones;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     The tone-change steps (#1254): set the tone of tone changes, add, move and remove one. Each is held, changes nothing
///     until Apply, applies as one undo step that one undo takes back, and is refused with a reason when it cannot run.
///     Lead starts on "clean" and uses "clean", "crunch" and "drive" (A to C); "spare" is a project tone it does not
///     use yet. Its tone changes: beat 9 crunch, beat 17 drive, beat 25 clean (none on a note).
/// </summary>
public sealed class ToneChangeStepProposalTests
{
    private const double SongMs = 16000;

    private sealed class Rig
    {
        public Rig()
        {
            CopyEditsStepProposalTests.MakeLeadClean(F);
            foreach (var key in new[] { "clean", "crunch", "drive", "spare" }) ToneProposalFixture.AddTone(F.Project, key).Name = key;
            var slots = ToneSlotAssignment.FromSlots("clean", "clean", "crunch", "drive", "");
            slots.ApplyTo(F.Arrangement);
            Add(9, "crunch");
            Add(17, "drive");
            Add(25, "clean");
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        }

        public ChartProposalFixture F { get; } = new();
        public HistoryService History { get; }
        public static ChartArrangementTarget Lead => new(0, "Lead");

        public void Add(int beat, string tone) => F.Arrangement.ToneChanges.Add(new ToneChange { Position = At(beat), ToneName = tone });

        public ChartProposalVerdict Propose(params ChartOperationStep[] steps) =>
            F.Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = steps });

        /// <summary>Held, nothing written while it waits, applied as ONE undo step; undo restores, redo writes it again.</summary>
        public void HoldApplyUndo(string expected, params ChartOperationStep[] steps)
        {
            var before = State(F.Arrangement);
            var verdict = Propose(steps);
            Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
            Assert.Equal(before, State(F.Arrangement));

            Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(verdict.Proposal!.Id, F.Project, History));
            Assert.Single(History.GetUndoSteps());
            Assert.Equal(expected, State(F.Arrangement));

            History.Undo();
            Assert.Equal(before, State(F.Arrangement));
            History.Redo();
            Assert.Equal(expected, State(F.Arrangement));
        }

        public void Refused(string code, string reasonPart, params ChartOperationStep[] steps)
        {
            var verdict = Propose(steps);
            Assert.False(verdict.IsHeld, "the proposal was held");
            var rejection = verdict.Rejections.Single();
            Assert.Equal(code, rejection.Code);
            Assert.Contains(reasonPart, rejection.Reason, StringComparison.Ordinal);
        }
    }

    /// <summary>The slots, then each tone change as beat:tone in stored order.</summary>
    private static string State(Arrangement a) =>
        $"{a.ToneBase}/{a.ToneA}/{a.ToneB}/{a.ToneC}/{a.ToneD}/+{(ToneSlotPlanner.IsTicked(a, "spare") ? "spare" : "")}|" +
        string.Join(";", a.ToneChanges.Select(c => $"{c.Position}:{c.ToneName}"));

    private static ToneChangePick Index(int i) => new(i, null);

    private static ToneChangePick Pos(int beat) => new(null, At(beat));

    // A to D never change any more; "+spare" is the project tone the step ticked for the arrangement.
    private static string Slots(string ticked = "") => $"clean/clean/crunch/drive//+{ticked}|";

    [Fact]
    public void SetToneChangeTone_PointsTheNamedChangesAtTheTone_ByIndexAndByPosition()
    {
        new Rig().HoldApplyUndo(Slots() + $"{At(9)}:crunch;{At(17)}:drive;{At(25)}:crunch",
            new SetToneChangeToneStep(Rig.Lead, [Index(2)], "crunch", false));
        new Rig().HoldApplyUndo(Slots() + $"{At(9)}:drive;{At(17)}:crunch;{At(25)}:clean",
            new SetToneChangeToneStep(Rig.Lead, [Pos(9)], "drive", false), new SetToneChangeToneStep(Rig.Lead, [Pos(17)], "crunch", false));
    }

    [Fact]
    public void SetToneChangeTone_ToAToneTheArrangementDoesNotUse_TicksItInTheSameUndoStep()
    {
        var r = new Rig();
        r.HoldApplyUndo(Slots("spare") + $"{At(9)}:crunch;{At(17)}:spare;{At(25)}:clean",
            new SetToneChangeToneStep(Rig.Lead, [Index(1)], "spare", false));
    }

    [Fact]
    public void SetToneChangeTone_IsRefused_ForAToneTheProjectLacks_AMissingChange_AndNoChange()
    {
        var r = new Rig();
        r.Refused(Codes.UnknownTone, "nope", new SetToneChangeToneStep(Rig.Lead, [Index(0)], "nope", true));
        r.Refused(Codes.UnknownToneChange, "index 3", new SetToneChangeToneStep(Rig.Lead, [Index(3)], "drive", false));
        r.Refused(Codes.UnknownToneChange, "get_tone_changes", new SetToneChangeToneStep(Rig.Lead, [Pos(10)], "drive", false));
        r.Refused(Codes.NoChange, "already", new SetToneChangeToneStep(Rig.Lead, [Index(0)], "crunch", false));
        r.Refused(Codes.UnknownArrangement, "Rhythm", new SetToneChangeToneStep(new ChartArrangementTarget(0, "Rhythm"), [Index(0)], "drive", false));
    }

    [Fact]
    public void AddToneChange_AtABeatOrATime_AddsOneChange()
    {
        new Rig().HoldApplyUndo(Slots() + $"{At(9)}:crunch;{At(17)}:drive;{At(25)}:clean;{At(27)}:crunch",
            new AddToneChangeStep(Rig.Lead, new ToneChangePlace(At(27), null), "crunch", false, SongMs));
        new Rig().HoldApplyUndo(Slots("spare") + $"{At(9)}:crunch;{At(17)}:drive;{At(25)}:clean;{At(27)}:spare",
            new AddToneChangeStep(Rig.Lead, new ToneChangePlace(null, 13500), "spare", true, SongMs));
    }

    [Fact]
    public void AddToneChange_IsRefused_OutsideTheSong_OnAnotherChange_OnANote()
    {
        var r = new Rig();
        r.Refused(Codes.OutsideSong, "outside the song", new AddToneChangeStep(Rig.Lead, new ToneChangePlace(null, 16500), "crunch", false, SongMs));
        r.Refused(Codes.OutsideSong, "outside the song", new AddToneChangeStep(Rig.Lead, new ToneChangePlace(null, -1), "crunch", false, SongMs));
        r.Refused(Codes.Conflict, "already there", new AddToneChangeStep(Rig.Lead, new ToneChangePlace(At(17), null), "crunch", false, SongMs));
        r.Refused(Codes.Malformed, "exactly one", new AddToneChangeStep(Rig.Lead, new ToneChangePlace(At(27), 13500), "crunch", false, SongMs));
        // On a note's onset the editor's own check (I30) flags it, so the proposal adds a finding.
        r.Refused(Codes.Rules, "I30", new AddToneChangeStep(Rig.Lead, new ToneChangePlace(At(20), null), "crunch", false, SongMs));
    }

    [Fact]
    public void MoveToneChange_MovesOneChange_AndRefusesToPassOrLandOnAnother()
    {
        new Rig().HoldApplyUndo(Slots() + $"{At(11)}:crunch;{At(17)}:drive;{At(25)}:clean",
            new MoveToneChangeStep(Rig.Lead, Index(0), new ToneChangePlace(At(11), null), SongMs));
        new Rig().HoldApplyUndo(Slots() + $"{At(9)}:crunch;{At(19)}:drive;{At(25)}:clean",
            new MoveToneChangeStep(Rig.Lead, Pos(17), new ToneChangePlace(null, 9500), SongMs));

        var r = new Rig();
        r.Refused(Codes.Conflict, "pass or land", new MoveToneChangeStep(Rig.Lead, Index(0), new ToneChangePlace(At(19), null), SongMs));
        r.Refused(Codes.Conflict, "pass or land", new MoveToneChangeStep(Rig.Lead, Index(0), new ToneChangePlace(At(17), null), SongMs));
        r.Refused(Codes.OutsideSong, "outside the song", new MoveToneChangeStep(Rig.Lead, Index(2), new ToneChangePlace(null, 17000), SongMs));
        r.Refused(Codes.NoChange, "already there", new MoveToneChangeStep(Rig.Lead, Index(2), new ToneChangePlace(At(25), null), SongMs));
        r.Refused(Codes.UnknownToneChange, "index 7", new MoveToneChangeStep(Rig.Lead, Index(7), new ToneChangePlace(At(27), null), SongMs));
    }

    [Fact]
    public void RemoveToneChange_RemovesTheNamedChanges_AndRefusesAMissingOne()
    {
        new Rig().HoldApplyUndo(Slots() + $"{At(9)}:crunch;{At(25)}:clean",
            new RemoveToneChangesStep(Rig.Lead, [Index(1)]));
        new Rig().HoldApplyUndo(Slots(),
            new RemoveToneChangesStep(Rig.Lead, [Pos(9), Index(1), Index(2)]));
        new Rig().Refused(Codes.UnknownToneChange, "index 4", new RemoveToneChangesStep(Rig.Lead, [Index(4)]));
        new Rig().Refused(Codes.Malformed, "names no tone change", new RemoveToneChangesStep(Rig.Lead, []));
    }
}
