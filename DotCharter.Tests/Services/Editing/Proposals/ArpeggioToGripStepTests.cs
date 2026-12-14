using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1572: one step turns arpeggio hand shapes into normal grips: split where the grip changes, an existing normal
///     template reused, the arpeggio template left unused removed, and the same objects written again on a redo.
/// </summary>
public sealed class ArpeggioToGripStepTests
{
    private const int ArpId = 10;
    private static readonly AppConfig Config = new();
    private static readonly ChartArrangementTarget Lead = new(0, "Lead");

    private sealed class Rig
    {
        public Rig()
        {
            CopyEditsStepProposalTests.MakeLeadClean(F);
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        }

        public ChartProposalFixture F { get; } = new();
        public HistoryService History { get; }

        /// <summary>An arpeggio template on <paramref name="frets" /> and a bar over beats 28 to <paramref name="end" /> with these notes.</summary>
        public void AddArpeggio(Dictionary<int, int> frets, Dictionary<int, int> fingers, int end, params (int Beat, int String, int Fret)[] notes)
        {
            var template = new ChordTemplate { Id = ArpId, Name = "Arp", Arpeggio = true, Frets = frets, Fingers = fingers };
            F.Arrangement.ChordTemplates.Add(template);
            F.Level.HandShapes.Add(new HandShape { Position = At(28), EndPosition = At(end), TemplateId = ArpId, Name = "Arp" });
            foreach (var (beat, @string, fret) in notes) F.Level.Notes.Add(new GuitarNote { Position = At(beat), StringIndex = @string, Fret = fret });
        }

        public ChartProposalVerdict Propose(ArpeggioToGripStep step) =>
            F.Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = [step] });

        public static ArpeggioToGripStep Step(int from = 28, int to = 40) => new(new ChordStepSpan(Lead, null, At(from), At(to)), Config);

        public string State() => string.Join("|",
            string.Join(";", F.Level.HandShapes.OrderBy(h => h.Position).Select(h => $"{h.Position.BeatId}-{h.EndPosition.BeatId}:{h.TemplateId}")),
            string.Join(";", F.Arrangement.ChordTemplates.Select(t => $"{t.Id}{(t.IsArpeggio ? "a" : "")}")));

        public ChartProposal Apply(ArpeggioToGripStep step)
        {
            var verdict = Propose(step);
            Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
            Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(verdict.Proposal!.Id, F.Project, History));
            Assert.Single(History.GetUndoSteps());
            return verdict.Proposal;
        }
    }

    [Fact]
    public void AUniqueGrip_BecomesOneNormalTemplate_AndTheArpeggioTemplateGoes()
    {
        var r = new Rig();
        r.AddArpeggio(new() { [1] = 4, [2] = 6, [3] = 6 }, new() { [1] = 1, [2] = 3, [3] = 4 }, 32, (28, 1, 4), (29, 2, 6), (30, 3, 6), (31, 2, 6));
        var before = r.State();
        var templatesBefore = r.F.Arrangement.ChordTemplates.Count;

        r.Apply(Rig.Step());

        var bar = r.F.Level.HandShapes.Single(h => h.Position == At(28));
        var template = r.F.Arrangement.FindChordTemplate(bar.TemplateId)!;
        Assert.False(template.IsArpeggio);
        Assert.Equal(new[] { 4, 6, 6 }, new[] { template.GetFret(1), template.GetFret(2), template.GetFret(3) });
        Assert.Equal(new[] { 1, 3, 4 }, new[] { template.Fingers[1], template.Fingers[2], template.Fingers[3] });
        Assert.DoesNotContain(r.F.Arrangement.ChordTemplates, t => t.IsArpeggio);
        Assert.Equal(templatesBefore, r.F.Arrangement.ChordTemplates.Count);

        r.History.Undo();
        Assert.Equal(before, r.State());
    }

    [Fact]
    public void AGripThatDuplicatesAnExistingTemplate_ReusesIt_AndMintsNothing()
    {
        var r = new Rig();
        r.AddArpeggio(new() { [1] = 3, [2] = 5, [3] = 5 }, new() { [1] = 1, [2] = 3, [3] = 4 }, 32, (28, 1, 3), (29, 2, 5), (30, 3, 5), (31, 2, 5));
        var templatesBefore = r.F.Arrangement.ChordTemplates.Count;

        r.Apply(Rig.Step());

        Assert.Equal(PowerC, r.F.Level.HandShapes.Single(h => h.Position == At(28)).TemplateId);
        Assert.Equal(templatesBefore - 1, r.F.Arrangement.ChordTemplates.Count);
        Assert.DoesNotContain(r.F.Arrangement.ChordTemplates, t => t.IsArpeggio);
    }

    [Fact]
    public void ARangeWithAGripChange_SplitsWhereTheGripChanges()
    {
        var r = new Rig();
        r.AddArpeggio(new() { [1] = 4, [2] = 6, [3] = 6 }, new() { [1] = 1, [2] = 3, [3] = 4 }, 34,
            (28, 1, 4), (29, 2, 6), (30, 3, 6), (31, 1, 3), (32, 2, 5));

        r.Apply(Rig.Step());

        var bars = r.F.Level.HandShapes.Where(h => h.Position >= At(28)).OrderBy(h => h.Position).ToList();
        Assert.Equal(2, bars.Count);
        // The editor's spacing pass leaves a small gap before the next bar.
        Assert.Equal(At(28), bars[0].Position);
        Assert.InRange(bars[0].EndPosition.BeatId, 30, 30);
        Assert.True(bars[0].EndPosition < At(31));
        Assert.Equal((At(31), At(34)), (bars[1].Position, bars[1].EndPosition));
        Assert.NotEqual(bars[0].TemplateId, bars[1].TemplateId);
        Assert.All(bars, b => Assert.False(r.F.Arrangement.FindChordTemplate(b.TemplateId)!.IsArpeggio));
        Assert.DoesNotContain(r.F.Arrangement.ChordTemplates, t => t.IsArpeggio);
    }

    [Fact]
    public void ARedo_AndARerunOfTheProposal_WriteTheSameObjects()
    {
        var r = new Rig();
        r.AddArpeggio(new() { [1] = 4, [2] = 6, [3] = 6 }, new() { [1] = 1, [2] = 3, [3] = 4 }, 32, (28, 1, 4), (29, 2, 6), (30, 3, 6));
        var held = r.Propose(Rig.Step());
        Assert.True(held.IsHeld);
        Assert.Equal(r.State(), r.State());
        var again = r.Propose(Rig.Step());
        Assert.True(again.IsHeld);

        r.F.Host.Apply(held.Proposal!.Id, r.F.Project, r.History);
        var applied = r.State();
        var minted = r.F.Arrangement.ChordTemplates.Single(t => t.Id == r.F.Level.HandShapes.Single(h => h.Position == At(28)).TemplateId);
        var bar = r.F.Level.HandShapes.Single(h => h.Position == At(28));

        r.History.Undo();
        r.History.Redo();

        Assert.Equal(applied, r.State());
        Assert.Same(minted, r.F.Arrangement.ChordTemplates.Single(t => t.Id == minted.Id));
        Assert.Same(bar, r.F.Level.HandShapes.Single(h => h.Position == At(28)));
    }

    [Fact]
    public void IsRefused_WhenNoHandShapeInTheRangeIsAnArpeggio()
    {
        var r = new Rig();
        var verdict = r.Propose(Rig.Step(8, 14));

        Assert.False(verdict.IsHeld);
        Assert.Equal(Codes.NoChange, verdict.Rejections.Single().Code);
    }

    [Fact]
    public void IsOnTheRegistry() => Assert.Contains(typeof(ArpeggioToGripStep), ChartOperationRegistry.Default.StepTypes);
}
