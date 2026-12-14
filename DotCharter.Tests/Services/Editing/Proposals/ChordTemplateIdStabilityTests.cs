using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1369: template ids inside one proposal name the templates as they were before its first step. Remove unused
///     renumbers the templates when their ids are list positions, so without this a later step's id would hit the next
///     shape along. A template can also be named by its frets (<c>x-3-5-5-x-x</c>) instead of its id.
/// </summary>
public sealed class ChordTemplateIdStabilityTests
{
    // C5 as a fret string, lowest string first.
    private const string C5Frets = "x-3-5-5-x-x";

    private static ChartArrangementTarget Lead => new(0, "Lead");

    // The fixture's templates moved up one id, with an unused template put in front as id 0: every id is its list
    // position, so Remove unused renumbers C5 from 1 to 0 and G5 from 2 to 1.
    private static (ChartProposalFixture F, ChordTemplate C5, ChordTemplate G5) Rig()
    {
        var f = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(f);
        var c5 = f.TemplateById(PowerC);
        var g5 = f.TemplateById(PowerG);
        foreach (var template in f.Arrangement.ChordTemplates) template.Id++;
        foreach (var level in f.Arrangement.Levels)
        {
            foreach (var chord in level.Chords.Where(c => c.TemplateId >= 0)) chord.TemplateId++;
            foreach (var shape in level.HandShapes.Where(h => h.TemplateId >= 0)) shape.TemplateId++;
        }

        f.Arrangement.ChordTemplates.Insert(0, new ChordTemplate { Id = 0, Name = "Spare", Frets = new() { [0] = 7, [1] = 9 }, Fingers = new() { [0] = 1, [1] = 3 } });
        return (f, c5, g5);
    }

    private static ChartProposalVerdict Propose(ChartProposalFixture f, params ChartOperationStep[] steps) =>
        f.Host.Propose(f.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", f.Project.GetRevision()) { Operations = steps });

    private static void Apply(ChartProposalFixture f, ChartProposalVerdict verdict)
    {
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
        var state = new ProjectState { ActiveProject = f.Project, ActiveArrangement = f.Arrangement, ActiveLevel = f.Level };
        var history = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(verdict.Proposal!.Id, f.Project, history));
    }

    [Fact]
    public void AnIdAfterRemoveUnused_StillNamesTheTemplateItNamedBefore()
    {
        var (f, c5, g5) = Rig();

        Apply(f, Propose(f, new RemoveUnusedChordTemplatesStep(Lead), new SetChordTemplatePinnedStep(Lead, 1, true)));

        Assert.Equal(0, c5.Id);
        Assert.True(c5.Pinned);
        Assert.False(g5.Pinned);
    }

    [Fact]
    public void AnIdAnEarlierStepRemoved_IsRefusedAsGone()
    {
        var (f, _, _) = Rig();

        var verdict = Propose(f, new DeleteChordTemplateStep(Lead, 0), new SetChordTemplatePinnedStep(Lead, 0, true));

        var rejection = Assert.Single(verdict.Rejections);
        Assert.Equal(Codes.UnknownTemplate, rejection.Code);
        Assert.Contains("earlier step", rejection.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void TemplateFrets_NameTheTemplateWithThoseFrets_AfterARenumber()
    {
        var (f, c5, g5) = Rig();
        var pin = new SetChordTemplatePinnedStep(Lead, -1, true)
        {
            TemplateFrets = new Dictionary<string, string> { [ChordTemplateRefs.TemplateId] = C5Frets }
        };

        Apply(f, Propose(f, new RemoveUnusedChordTemplatesStep(Lead), pin));

        Assert.True(c5.Pinned);
        Assert.False(g5.Pinned);
    }

    [Fact]
    public void TemplateFrets_AreRefused_WhenNoneOrTwoTemplatesHaveThem_OrTheyAreMalformed()
    {
        var (f, c5, _) = Rig();
        static SetChordTemplatePinnedStep Pin(string frets) => new(Lead, -1, true)
        {
            TemplateFrets = new Dictionary<string, string> { [ChordTemplateRefs.TemplateId] = frets }
        };

        Assert.Equal(Codes.UnknownTemplate, Assert.Single(Propose(f, Pin("x-x-x-x-x-0")).Rejections).Code);
        Assert.Equal(Codes.Malformed, Assert.Single(Propose(f, Pin("3-5")).Rejections).Code);
        f.Arrangement.ChordTemplates.Add(new ChordTemplate { Id = 9, Name = "C5 again", Frets = new(c5.Frets), Fingers = new(c5.Fingers) });
        Assert.Equal(Codes.TemplateAmbiguous, Assert.Single(Propose(f, Pin(C5Frets)).Rejections).Code);
    }
}
