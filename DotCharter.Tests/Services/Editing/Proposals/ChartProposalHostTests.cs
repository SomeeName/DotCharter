using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>Held chart proposals: create, check, list, withdraw, apply (one undo step) and reject, per kind.</summary>
public sealed class ChartProposalHostTests
{
    private static readonly int[] PowerCBarre = [-1, 1, 3, 3, -1, -1];

    [Fact]
    public void Fingering_IsHeld_AppliedAsOneUndoStep_AndUndoRestoresTheChart()
    {
        var f = new ChartProposalFixture();
        var before = f.Snapshot();
        var verdict = Propose(f, f.Request(ChartProposalKind.Fingering) with { Chords = [f.Chord(8, PowerCBarre)] });

        var proposal = AssertHeld(verdict);
        Assert.Equal(before, f.Snapshot());
        var marks = f.Host.Marks(proposal.Id, f.Project);
        Assert.Equal([f.ChordAt(8)], marks.Sounds.Chords);

        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(proposal.Id, f.Project, f.History));

        Assert.Single(f.History.GetUndoSteps());
        var chord = f.ChordAt(8);
        Assert.NotEqual(PowerC, chord.TemplateId);
        Assert.Equal(PowerCBarre, ChartSoundFacts.FingerArray(f.TemplateById(chord.TemplateId), 6));
        Assert.Equal([1, 3, 4], f.TemplateById(PowerC).Fingers.Values.Order());
        Assert.Equal(PowerC, f.ChordAt(10).TemplateId);
        var changed = f.Level.Chords.Where(c => c.TemplateId != PowerCAt(before, c)).ToList();
        Assert.Equal(marks.Sounds.Chords, changed);
        Assert.Equal(ChartProposalStatus.Applied, f.Host.List().Single().Status);

        f.History.Undo();
        Assert.Equal(before, f.Snapshot());
    }

    [Fact]
    public void ChordName_IsWrittenThroughANewTemplate_NeverTheSharedOne()
    {
        var f = new ChartProposalFixture();
        var proposal = AssertHeld(Propose(f, f.Request(ChartProposalKind.ChordNames) with { Chords = [f.Chord(8, name: "C5 power")] }));

        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(proposal.Id, f.Project, f.History));

        Assert.Equal("C5", f.TemplateById(PowerC).Name);
        Assert.Equal("C5 power", f.TemplateById(f.ChordAt(8).TemplateId).Name);
        Assert.Single(f.History.GetUndoSteps());
        f.History.Undo();
        Assert.Equal(PowerC, f.ChordAt(8).TemplateId);
    }

    [Fact]
    public void Anchors_AreHeld_AppliedAsOneUndoStep_AndUndoRestoresThem()
    {
        var f = new ChartProposalFixture();
        var before = f.Snapshot();
        var proposal = AssertHeld(Propose(f, f.Anchors(8, 16, new ProposalAnchor(At(8), 3, 5))));

        var marks = f.Host.Marks(proposal.Id, f.Project);
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(proposal.Id, f.Project, f.History));

        var anchor = f.Level.Anchors.Single(a => a.Position == At(8));
        Assert.Equal(5, anchor.Width);
        Assert.Equal([anchor], marks.Sounds.AddedAnchors);
        Assert.Single(f.History.GetUndoSteps());
        f.History.Undo();
        Assert.Equal(before, f.Snapshot());
    }

    [Fact]
    public void Structure_IsHeld_AppliedAsOneUndoStep_AndUndoRestoresIt()
    {
        var f = new ChartProposalFixture();
        var before = f.Snapshot();
        var proposal = AssertHeld(Propose(f, f.Request(ChartProposalKind.Structure) with
        {
            Structure = [new ChartStructureChange(ChartStructureOp.Rename, ChartStructureKind.Phrase, At(16), "verse", null, "chorus")]
        }));

        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(proposal.Id, f.Project, f.History));

        Assert.Equal("chorus", f.Arrangement.EventPoints.Single(e => e.Position == At(16)).Phrase);
        Assert.Single(f.History.GetUndoSteps());
        f.History.Undo();
        Assert.Equal(before, f.Snapshot());
    }

    [Fact]
    public void Withdraw_TakesOnlyTheSendersProposal_AndRejectEndsAHeldOne()
    {
        var f = new ChartProposalFixture();
        var first = AssertHeld(Propose(f, f.Request(ChartProposalKind.ChordNames) with { Chords = [f.Chord(8, name: "Ca")] }));
        var second = AssertHeld(Propose(f, f.Request(ChartProposalKind.ChordNames) with { Chords = [f.Chord(14, name: "Ga")] }));

        Assert.False(f.Host.Withdraw("Another client", first.Id));
        Assert.True(f.Host.Withdraw(Client, first.Id));
        Assert.True(f.Host.Reject(second.Id));

        Assert.Equal([ChartProposalStatus.Withdrawn, ChartProposalStatus.Rejected], f.Host.List(Client).Select(p => p.Status));
        Assert.Empty(f.Host.List("Another client"));
        Assert.Equal(ChartProposalApplyResult.NotHeld, f.Host.Apply(second.Id, f.Project, f.History));
        Assert.Equal(ChartProposalApplyResult.NotFound, f.Host.Apply("p99", f.Project, f.History));
        Assert.Empty(f.History.GetUndoSteps());
    }

    [Fact]
    public void AnEditToAGuardedChord_MakesTheProposalStale_AndApplyWritesNothing()
    {
        var f = new ChartProposalFixture();
        var proposal = AssertHeld(Propose(f, f.Request(ChartProposalKind.Fingering) with { Chords = [f.Chord(8, PowerCBarre)] }));
        f.ChordAt(8).TemplateId = PowerG;
        var edited = f.Snapshot();

        Assert.Equal(ChartProposalApplyResult.Stale, f.Host.Apply(proposal.Id, f.Project, f.History));

        Assert.Equal(edited, f.Snapshot());
        Assert.Empty(f.History.GetUndoSteps());
        Assert.Equal(ChartProposalStatus.Stale, f.Host.List().Single().Status);
        Assert.True(f.Host.Reject(proposal.Id));
    }

    [Fact]
    public void AnEditToAnEchoedNote_MakesAnAnchorProposalStale()
    {
        var f = new ChartProposalFixture();
        var proposal = AssertHeld(Propose(f, f.Anchors(0, 8, new ProposalAnchor(At(0), 5, 5))));
        f.Level.Notes[0].Fret = 6;

        Assert.Equal(ChartProposalApplyResult.Stale, f.Host.Apply(proposal.Id, f.Project, f.History));
        Assert.Empty(f.History.GetUndoSteps());
    }

    [Fact]
    public void AStaleRevision_IsRejected()
    {
        var f = new ChartProposalFixture();
        var request = f.Request(ChartProposalKind.Fingering) with { Chords = [f.Chord(8, PowerCBarre)] };
        f.Arrangement.MarkEdited();

        AssertRejected(Propose(f, request), Codes.StaleRevision);
    }

    [Fact]
    public void AWrongArrangementName_IsRejected()
    {
        var f = new ChartProposalFixture();
        var request = f.Request(ChartProposalKind.Fingering) with { ArrangementName = "Bass", Chords = [f.Chord(8, PowerCBarre)] };

        AssertRejected(Propose(f, request), Codes.UnknownArrangement);
    }

    [Fact]
    public void ChangedFrets_AreRejected_NotRepaired()
    {
        var f = new ChartProposalFixture();
        var chord = f.Chord(8, PowerCBarre) with { Frets = [-1, 3, 5, 6, -1, -1] };

        AssertRejected(Propose(f, f.Request(ChartProposalKind.Fingering) with { Chords = [chord] }), Codes.FretsChanged);
    }

    [Theory]
    [InlineData(new[] { -1, 1, 3, -1, -1, -1 }, Codes.FingerMissing)]
    [InlineData(new[] { 1, 1, 3, 4, -1, -1 }, Codes.FingerInvalid)]
    [InlineData(new[] { -1, 1, 3, 5, -1, -1 }, Codes.FingerInvalid)]
    public void BadFingers_AreRejected(int[] fingers, string code)
    {
        var f = new ChartProposalFixture();

        AssertRejected(Propose(f, f.Request(ChartProposalKind.Fingering) with { Chords = [f.Chord(8, fingers)] }), code);
    }

    [Fact]
    public void AChordThatIsNotThere_AndADuplicate_AreRejected()
    {
        var f = new ChartProposalFixture();
        var ghost = f.Chord(8, PowerCBarre) with { Position = At(9) };

        AssertRejected(Propose(f, f.Request(ChartProposalKind.Fingering) with { Chords = [ghost] }), Codes.UnknownSound);
        AssertRejected(Propose(f, f.Request(ChartProposalKind.Fingering) with
        {
            Chords = [f.Chord(8, PowerCBarre), f.Chord(8, PowerCBarre)]
        }), Codes.Duplicate);
    }

    [Fact]
    public void AnAnchorEchoMissingANote_IsRejected()
    {
        var f = new ChartProposalFixture();
        var request = f.Anchors(0, 8, new ProposalAnchor(At(0), 5, 5));

        AssertRejected(Propose(f, request with { Notes = request.Notes!.Skip(1).ToList() }), Codes.SoundMissing);
        AssertRejected(Propose(f, request with { Notes = [.. request.Notes!.Select(n => n with { Fret = n.Fret + 1 })] }),
            Codes.FretsChanged);
    }

    [Fact]
    public void AnAnchorProposalThatLeavesAPitchedSlideWithoutAnFhpShift_IsRejectedAsD123()
    {
        var f = new ChartProposalFixture();
        var half = new FractionalPosition(0, new Fraction(1, 2));
        // A slide from 5 to 6 on beat 2 and the FHP that follows it to 6, so the chart holds the shift now.
        var slide = f.Level.Notes.Single(n => n.Position == At(2) && n.StringIndex == 2);
        slide.SlideTo = 6;
        slide.Sustain = half;
        f.Level.Anchors.Add(new FretAnchor(At(2) + half, 6, 4));

        // The proposal states one FHP for the whole span, which takes the shift away again.
        var verdict = Propose(f, f.Anchors(0, 8, new ProposalAnchor(At(0), 5, 4)));

        Assert.False(verdict.IsHeld, "the proposal was held");
        Assert.Contains(verdict.Rejections, x => x.Code == Codes.Rules && x.Finding == "D123");
    }

    [Fact]
    public void AnAnchorProposalThatMovesTheHandOneFretAndStraightBack_IsRejectedAsD127()
    {
        var f = new ChartProposalFixture();

        // 5, then 6 for the 7 on beat 1 (which the hand on 5 plays with the ring finger too), then back to 5 (#1426).
        var verdict = Propose(f, f.Anchors(0, 8, new ProposalAnchor(At(0), 5, 4), new ProposalAnchor(At(1), 6, 4),
            new ProposalAnchor(At(2), 5, 4)));

        Assert.False(verdict.IsHeld, "the proposal was held");
        Assert.Contains(verdict.Rejections, x => x.Code == Codes.Rules && x.Finding == "D127");
    }

    [Fact]
    public void AnAnchorThatBreaksTheInspectorsRules_IsRejected()
    {
        var f = new ChartProposalFixture();

        var verdict = Propose(f, f.Anchors(0, 8, new ProposalAnchor(At(0), 12, 4)));

        AssertRejected(verdict, Codes.Rules);
        Assert.Contains("L0", verdict.Rejections[0].Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAnchorOnTheCapo_OrNotAtTheStart_OrTheSameAsTheChart_IsRejected()
    {
        var f = new ChartProposalFixture();
        f.Arrangement.Capo = 2;

        AssertRejected(Propose(f, f.Anchors(0, 8, new ProposalAnchor(At(0), 2, 4))), Codes.AnchorBelowCapo);
        AssertRejected(Propose(f, f.Anchors(0, 8, new ProposalAnchor(At(1), 5, 4))), Codes.AnchorAtStart);
        AssertRejected(Propose(f, f.Anchors(8, 16, new ProposalAnchor(At(8), 3, 4))), Codes.NoChange);
    }

    [Fact]
    public void AFieldOfAnotherKind_IsMalformed()
    {
        var f = new ChartProposalFixture();
        var request = f.Request(ChartProposalKind.Fingering) with { Chords = [f.Chord(8, PowerCBarre)], Notes = [] };

        AssertRejected(Propose(f, request), Codes.Malformed);
        AssertRejected(Propose(f, f.Request(ChartProposalKind.ChordNames) with { Chords = [f.Chord(8, PowerCBarre)] }),
            Codes.Malformed);
    }

    [Theory]
    [InlineData(ChartStructureOp.Add, ChartStructureKind.Section, null, null, 2, "chorus", Codes.OffGrid)]
    [InlineData(ChartStructureOp.Add, ChartStructureKind.Section, null, null, 4, "not a section", Codes.SectionName)]
    [InlineData(ChartStructureOp.Rename, ChartStructureKind.Phrase, 4, "intro", null, "solo", Codes.UnknownMarker)]
    [InlineData(ChartStructureOp.Rename, ChartStructureKind.Phrase, 16, "verse", null, "bad!name", Codes.PhraseName)]
    [InlineData(ChartStructureOp.Remove, ChartStructureKind.Phrase, 16, "verse", 20, null, Codes.Malformed)]
    public void ABadStructureChange_IsRejected(ChartStructureOp op, ChartStructureKind kind, int? from, string? oldName,
        int? to, string? name, string code)
    {
        var f = new ChartProposalFixture();
        var change = new ChartStructureChange(op, kind, from is { } b ? At(b) : null, oldName, to is { } t ? At(t) : null, name);

        AssertRejected(Propose(f, f.Request(ChartProposalKind.Structure) with { Structure = [change] }), code);
    }

    [Fact]
    public void OneSource_HoldsAtMostItsCap_AndNothingIsEvicted()
    {
        var f = new ChartProposalFixture();
        for (var i = 0; i < ChartProposalHost.MaxHeldPerSource; i++)
            AssertHeld(Propose(f, f.Request(ChartProposalKind.ChordNames) with { Chords = [f.Chord(8, name: "Cn" + i)] }));

        AssertRejected(Propose(f, f.Request(ChartProposalKind.ChordNames) with { Chords = [f.Chord(8, name: "Cx")] }), Codes.TooMany);
        Assert.Equal(ChartProposalHost.MaxHeldPerSource, f.Host.List(Client).Count);
        AssertHeld(Propose(f, f.Request(ChartProposalKind.ChordNames) with { Source = "Another client", Chords = [f.Chord(8, name: "Cx")] }));
    }

    private static ChartProposalVerdict Propose(ChartProposalFixture f, ChartProposalRequest request) =>
        f.Host.Propose(f.Project, request);

    private static ChartProposal AssertHeld(ChartProposalVerdict verdict)
    {
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(r => $"{r.Code}: {r.Reason}")));
        Assert.Equal(ChartProposalStatus.Held, verdict.Proposal!.Status);
        return verdict.Proposal;
    }

    private static void AssertRejected(ChartProposalVerdict verdict, string code)
    {
        Assert.False(verdict.IsHeld, "the proposal was held");
        // Every problem is listed, so a proposal with one kind of fault answers with that code on every row.
        Assert.NotEmpty(verdict.Rejections);
        Assert.All(verdict.Rejections, r => Assert.Equal(code, r.Code));
    }

    /// <summary>The chord's template id in a snapshot taken before the apply.</summary>
    private static int PowerCAt(string snapshot, Chord chord)
    {
        var chords = snapshot.Split('|')[0].Split(';');
        var entry = chords.First(c => c.StartsWith(chord.Position.BeatId + ":", StringComparison.Ordinal));
        return int.Parse(entry[(entry.IndexOf(':') + 1)..], System.Globalization.CultureInfo.InvariantCulture);
    }
}
