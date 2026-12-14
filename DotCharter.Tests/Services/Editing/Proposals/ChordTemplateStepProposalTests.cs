using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1283: the chord template steps. applyChordTemplate points the chords of a range (and the hand shapes over them)
///     at an existing template, as the editor's shape pick does; mergeChordTemplate and removeUnusedChordTemplates are
///     the Chord shapes panel's Merge into and Remove unused. Each is held, applies as one undo step that one undo takes
///     back, and is refused with its own code when it cannot run. The Lead's first three C5 chords and their hand shape
///     sit on an unnamed copy of C5 (template 7), the case an outside client has to clean up.
/// </summary>
public sealed partial class ChordTemplateStepProposalTests
{
    private const int Copy = 7;
    private static ChartArrangementTarget Lead => new(0, "Lead");

    private sealed class Rig
    {
        public Rig()
        {
            CopyEditsStepProposalTests.MakeLeadClean(F);
            F.Arrangement.ChordTemplates.Add(new ChordTemplate
            {
                Id = Copy, Name = "", Unnamed = true, Frets = new(F.TemplateById(PowerC).Frets), Fingers = new(F.TemplateById(PowerC).Fingers)
            });
            foreach (var beat in new[] { 8, 10, 12 }) F.ChordAt(beat).TemplateId = Copy;
            F.Level.HandShapes.Single(h => h.Position == At(8)).TemplateId = Copy;
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        }

        public ChartProposalFixture F { get; } = new();
        public HistoryService History { get; }

        public ChartProposalVerdict Propose(params ChartOperationStep[] steps) =>
            F.Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = steps });

        /// <summary>Held, nothing written while it waits, applied as ONE undo step; undo restores, redo writes it again.</summary>
        public void HoldApplyUndo(Action<Arrangement, ChartLevel> assertApplied, params ChartOperationStep[] steps)
        {
            var before = F.Snapshot();
            var verdict = Propose(steps);
            Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
            Assert.Equal(before, F.Snapshot());

            Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(verdict.Proposal!.Id, F.Project, History));
            Assert.Single(History.GetUndoSteps());
            assertApplied(F.Arrangement, F.Level);
            var applied = F.Snapshot();
            Assert.NotEqual(before, applied);

            History.Undo();
            Assert.Equal(before, F.Snapshot());
            History.Redo();
            Assert.Equal(applied, F.Snapshot());
        }

        public string NameOf(int beat) => F.Arrangement.FindChordTemplate(F.ChordAt(beat).TemplateId)!.Name;
    }

    private static ChordStepSpan Beats(int from, int to) => new(Lead, null, At(from), At(to));

    [Fact]
    public void ApplyChordTemplate_MovesTheChordsInTheRange_AndTheHandShapeOverThem()
    {
        var r = new Rig();

        r.HoldApplyUndo((arrangement, level) =>
        {
            Assert.All(new[] { 8, 10, 12 }, beat => Assert.Equal("C5", r.NameOf(beat)));
            Assert.Equal("C5", arrangement.FindChordTemplate(level.HandShapes.Single(h => h.Position == At(8)).TemplateId)!.Name);
            // The copy lost its last user, so it went with the move, as it does in the editor.
            Assert.DoesNotContain(arrangement.ChordTemplates, t => t.Unnamed && t.HasFrets(r.F.TemplateById(PowerC).Frets));
        }, new ApplyChordTemplateStep(Beats(8, 14), PowerC, null));
    }

    [Fact]
    public void ApplyChordTemplate_AtOnePosition_MovesOnlyThatChord_AndTheHandShapeOverIt()
    {
        var r = new Rig();
        // "Pass other" keeps both chords full, so neither is a repeat: one chord on the named grip between copies
        // then costs no repeat (else the move would add D113 and be refused).
        r.F.ChordAt(10).PassOtherNotes = true;
        r.F.ChordAt(12).PassOtherNotes = true;

        r.HoldApplyUndo((arrangement, level) =>
        {
            Assert.Equal("C5", r.NameOf(10));
            Assert.Equal("", r.NameOf(8));
            Assert.Equal("", r.NameOf(12));
            Assert.Equal("C5", arrangement.FindChordTemplate(level.HandShapes.Single(h => h.Position == At(8)).TemplateId)!.Name);
        }, new ApplyChordTemplateStep(Beats(10, 10), PowerC, null));
    }

    [Fact]
    public void ApplyChordTemplate_OnlyFrom_LeavesChordsOnOtherTemplates()
    {
        var r = new Rig();
        r.F.Arrangement.ChordTemplates.Add(new ChordTemplate
        {
            Id = 8, Name = "C5 b", Frets = new(r.F.TemplateById(PowerC).Frets), Fingers = new(r.F.TemplateById(PowerC).Fingers)
        });
        r.F.ChordAt(16).TemplateId = 8;
        r.F.ChordAt(18).TemplateId = Copy;

        r.HoldApplyUndo((_, _) =>
        {
            Assert.All(new[] { 8, 10, 12, 18 }, beat => Assert.Equal("C5", r.NameOf(beat)));
            Assert.Equal("C5 b", r.NameOf(16));
        }, new ApplyChordTemplateStep(Beats(8, 20), PowerC, Copy));
    }

    [Fact]
    public void ApplyChordTemplate_IsRefusedWhenTheTemplatesFretsAreNotTheChords()
    {
        var r = new Rig();
        var before = r.F.Snapshot();

        var verdict = r.Propose(new ApplyChordTemplateStep(Beats(8, 14), PowerG, null));
        AssertRejected(verdict, Codes.TemplateFrets, "frets are not those of the chord");
        Assert.Equal(At(8), verdict.Rejections.Single().At);
        AssertRejected(r.Propose(new ApplyChordTemplateStep(Beats(8, 14), 99, null)), Codes.UnknownTemplate, "no chord template 99");
        AssertRejected(r.Propose(new ApplyChordTemplateStep(Beats(16, 20), PowerC, null)), Codes.NoChange, "no chord there");
        // The G5 at beat 14 is in the range: one chord the template does not describe refuses the whole step.
        AssertRejected(r.Propose(new ApplyChordTemplateStep(Beats(8, 16), PowerC, null)), Codes.TemplateFrets, "frets are not those");
        AssertRejected(r.Propose(new ApplyChordTemplateStep(Beats(16, 8), PowerC, null)), Codes.Malformed, "ends before it starts");
        Assert.Equal(before, r.F.Snapshot());
    }

    [Fact]
    public void MergeChordTemplate_MovesEveryUse_AndRemovesTheSource()
    {
        var r = new Rig();

        r.HoldApplyUndo((arrangement, level) =>
        {
            Assert.All(new[] { 8, 10, 12 }, beat => Assert.Equal("C5", r.NameOf(beat)));
            Assert.Equal("C5", arrangement.FindChordTemplate(level.HandShapes.Single(h => h.Position == At(8)).TemplateId)!.Name);
            Assert.DoesNotContain(arrangement.ChordTemplates, t => t.Unnamed && t.HasFrets(r.F.TemplateById(PowerC).Frets));
        }, new MergeChordTemplateStep(Lead, Copy, PowerC));
    }

    [Fact]
    public void MergeChordTemplate_IsRefusedWithThePanelsReasons()
    {
        var r = new Rig();
        r.F.Arrangement.ChordTemplates.Add(new ChordTemplate { Id = 8, Name = "C5 arp", Arpeggio = true, Frets = new(r.F.TemplateById(PowerC).Frets) });
        r.F.Arrangement.ChordTemplates.Add(new ChordTemplate { Id = 9, Name = "Spare", Frets = new(r.F.TemplateById(PowerC).Frets) });
        var before = r.F.Snapshot();

        AssertRejected(r.Propose(new MergeChordTemplateStep(Lead, Copy, Copy)), Codes.SameTemplate, "itself");
        AssertRejected(r.Propose(new MergeChordTemplateStep(Lead, Copy, PowerG)), Codes.TemplateFrets, "different frets");
        AssertRejected(r.Propose(new MergeChordTemplateStep(Lead, Copy, 8)), Codes.TemplateArpeggio, "arpeggio");
        AssertRejected(r.Propose(new MergeChordTemplateStep(Lead, 9, PowerC)), Codes.TemplateUnused, "nothing uses template 9");
        AssertRejected(r.Propose(new MergeChordTemplateStep(Lead, 99, PowerC)), Codes.UnknownTemplate, "no chord template 99");
        Assert.Equal(before, r.F.Snapshot());
    }

    [Fact]
    public void RemoveUnusedChordTemplates_RemovesOnlyTheUnused_AndIsRefusedWhenEveryOneIsUsed()
    {
        var r = new Rig();
        r.F.Arrangement.ChordTemplates.Add(new ChordTemplate { Id = 9, Name = "Spare", Frets = new() { [3] = 5, [4] = 7 } });
        // MakeLeadClean moved the only Emin chord onto C5, so Emin is unused too.
        var count = r.F.Arrangement.ChordTemplates.Count;

        r.HoldApplyUndo((arrangement, _) =>
        {
            Assert.DoesNotContain(arrangement.ChordTemplates, t => t.Name is "Spare" or "Emin");
            Assert.Equal(count - 2, arrangement.ChordTemplates.Count);
            Assert.Contains(arrangement.ChordTemplates, t => t.Id == Copy);
        }, new RemoveUnusedChordTemplatesStep(Lead));

        var clean = new Rig();
        clean.F.Arrangement.ChordTemplates.Remove(clean.F.TemplateById(OpenEm));
        AssertRejected(clean.Propose(new RemoveUnusedChordTemplatesStep(Lead)), Codes.NoChange, "in use");
    }

    [Fact]
    public void EveryChordTemplateStep_IsOnTheAllowList()
    {
        Assert.Contains(typeof(ApplyChordTemplateStep), ChartOperationRegistry.Default.StepTypes);
        Assert.Contains(typeof(MergeChordTemplateStep), ChartOperationRegistry.Default.StepTypes);
        Assert.Contains(typeof(RemoveUnusedChordTemplatesStep), ChartOperationRegistry.Default.StepTypes);
    }

    private static void AssertRejected(ChartProposalVerdict verdict, string code, string reasonPart)
    {
        Assert.False(verdict.IsHeld, "the proposal was held");
        var rejection = verdict.Rejections.Single();
        Assert.Equal(code, rejection.Code);
        Assert.Contains(reasonPart, rejection.Reason, StringComparison.Ordinal);
    }
}
