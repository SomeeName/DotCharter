using System.Diagnostics;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Export.Rocksmith;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1551: checking twenty held proposals after one applied change must not walk every note once per proposal. The
///     timing is only logged (never asserted); the structure is asserted: each project part is read once per revision
///     however many proposals ask, and a second pass at the same revision reads nothing.
/// </summary>
public sealed class ProposalStalenessCostTests(ITestOutputHelper output)
{
    private const int NotesPerArrangement = 5000;
    private const int Arrangements = 4;
    private const int Held = 20;

    private sealed class Rig
    {
        public Rig()
        {
            CopyEditsStepProposalTests.MakeLeadClean(F);
            for (var beat = F.Project.Beats.Count; beat <= 2200; beat++)
                F.Project.Beats.Add(new BeatMarker { Time = beat * 500.0, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4 });
            Fill(F.Level);
            for (var i = 1; i < Arrangements; i++)
            {
                var arrangement = new Arrangement { Name = "Extra" + i, Tuning = ["E", "A", "D", "G", "B", "e"] };
                var level = new ChartLevel();
                Fill(level);
                arrangement.Levels.Add(level);
                F.Project.Arrangements.Add(arrangement);
            }

            foreach (var light in RsDefaultShowlights.For(F.Project.Beats)) F.Project.Showlights.Add(light);
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        }

        public ChartProposalFixture F { get; } = new();
        public HistoryService History { get; }

        private static void Fill(ChartLevel level)
        {
            for (var i = 0; i < NotesPerArrangement; i++)
                level.Notes.Add(new GuitarNote { Position = At(8 + i / 5), StringIndex = i % 5, Fret = 3 + i % 7 });
        }

        public ChartProposal Hold(ChartOperationStep step)
        {
            var verdict = F.Host.Propose(F.Project,
                new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = [step] });
            Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
            return verdict.Proposal!;
        }
    }

    private static (Rig Rig, List<ChartProposal> Held) HoldTwenty()
    {
        var r = new Rig();
        var held = new List<ChartProposal>();
        for (var i = 0; i < 10; i++) held.Add(r.Hold(new SetMeasureTempoStep(2 + i, 3 + i, 90 + i)));
        for (var i = 0; i < 5; i++) held.Add(r.Hold(new SetBookmarkStep(i + 1, 1000 + i)));
        for (var i = 0; i < 5; i++)
        {
            var ms = TimelineMath.CalculateTimeMs(r.F.Project.Showlights[i % r.F.Project.Showlights.Count].Position, r.F.Project.Beats);
            held.Add(r.Hold(new MoveShowlightStep(i % r.F.Project.Showlights.Count, ms + 10 + i)));
        }

        Assert.Equal(Held, held.Count);
        var change = r.Hold(new SetBookmarkStep(9, 9000));
        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(change.Id, r.F.Project, r.History));
        return (r, held);
    }

    [Fact]
    public void TwentyHeldProposals_AfterOneChange_AreCheckedWithoutRescanningNotesPerProposal()
    {
        var (r, held) = HoldTwenty();
        var hashes = r.F.Host.PartHashes;
        var before = hashes.Reads;
        var scansBefore = hashes.ArrangementScans;

        var watch = Stopwatch.StartNew();
        foreach (var proposal in held) r.F.Host.OutOfDateReason(proposal.Id, r.F.Project);
        watch.Stop();
        var first = hashes.Reads - before;
        output.WriteLine($"staleness pass over {Held} proposals, {Arrangements} x {NotesPerArrangement} notes: {watch.Elapsed.TotalMilliseconds:F1} ms, {first} part reads");

        // Parts read: the grid, the arrangements, the show lights, the bookmarks and five more at most; never one per proposal.
        Assert.InRange(first, 1, 8);

        before = hashes.Reads;
        foreach (var proposal in held) r.F.Host.OutOfDateReason(proposal.Id, r.F.Project);
        Assert.Equal(before, hashes.Reads);

        // Each arrangement is scanned (every note read) at most once for the change, not once per proposal.
        var scans = hashes.ArrangementScans;
        Assert.True(scans - scansBefore <= Arrangements, $"{scans - scansBefore} arrangement scans for {Arrangements} arrangements");

        // One more applied change, then the same pass again with everything warm: that is the cost a charter sees.
        var more = r.Hold(new SetBookmarkStep(8, 8000));
        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(more.Id, r.F.Project, r.History));
        scansBefore = hashes.ArrangementScans;
        watch.Restart();
        foreach (var proposal in held) r.F.Host.OutOfDateReason(proposal.Id, r.F.Project);
        watch.Stop();
        Assert.True(hashes.ArrangementScans - scansBefore <= Arrangements);
        output.WriteLine($"warm staleness pass after the next change: {watch.Elapsed.TotalMilliseconds:F1} ms");
    }
}
