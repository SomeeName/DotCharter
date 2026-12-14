using DotCharter.Mcp;
using DotCharter.Mcp.Tools;
using DotCharter.Services.Editing.FretAnchors;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     A dry run's preview and a held proposal's after picture must not swallow every exception into "no change".
///     A step whose planner fails with a bug must come back as an error with a log line; only a chart that does not
///     fit the proposal (a stale chart) may still read as nothing to show.
/// </summary>
public sealed class ChartProposalPlannerFaultTests
{
    [Fact]
    public void DryRun_PlannerBug_IsAnErrorWithALogLine_AndMcpAnswersAnError()
    {
        var rig = new Rig(new NullReferenceException("planner bug"), throwAfterCheck: true);

        var verdict = rig.Host.Propose(rig.F.Project, rig.Request() with { DryRun = true });

        Assert.True(verdict.IsDryRun);
        Assert.NotNull(verdict.PreviewError);
        Assert.Contains("planner bug", verdict.PreviewError);
        Assert.Contains(AddEventStep.Name, verdict.PreviewError);
        var line = Assert.Single(rig.Logger.Entries, e => e.Level == "WARN");
        Assert.IsType<NullReferenceException>(line.Exception);
        var error = Assert.Throws<McpToolException>(() => McpProposalTools.Answer(new McpGrid(rig.F.Project.Beats), verdict, null));
        Assert.Contains("planner bug", error.Message);
    }

    [Fact]
    public void BuildAfter_PlannerBug_ThrowsWithTheReason_AndLogs()
    {
        var rig = new Rig(new NullReferenceException("planner bug"));
        var held = rig.Hold();

        rig.Planner.Armed = true;
        var error = Assert.Throws<InvalidOperationException>(() => rig.Host.BuildAfter(rig.F.Project, held.Id));

        Assert.Contains("planner bug", error.Message);
        Assert.IsType<NullReferenceException>(error.InnerException);
        Assert.Single(rig.Logger.Entries, e => e.Level == "WARN");
    }

    [Fact]
    public void StaleChart_StillReadsAsNothingToShow_WithoutALogLine()
    {
        var rig = new Rig(new KeyNotFoundException("the measure is gone"));
        var held = rig.Hold();

        rig.Planner.Armed = true;
        Assert.Null(rig.Host.BuildAfter(rig.F.Project, held.Id));
        var dry = new Rig(new KeyNotFoundException("the measure is gone"), throwAfterCheck: true);
        var verdict = dry.Host.Propose(dry.F.Project, dry.Request() with { DryRun = true });

        Assert.Null(verdict.PreviewError);
        Assert.DoesNotContain(rig.Logger.Entries, e => e.Level == "WARN");
        Assert.DoesNotContain(dry.Logger.Entries, e => e.Level == "WARN");
    }

    private sealed class Rig
    {
        public Rig(Exception fault, bool throwAfterCheck = false)
        {
            Planner = new FaultingPlanner(fault, throwAfterCheck);
            Host = new ChartProposalHost(F.Fingering, new ChartQualityReporter(new ArrangementValidationService(new FakeAppLogger())),
                new FretAnchorGenerationService(), Logger)
            {
                Operations = new ChartOperationRegistry([Planner])
            };
        }

        public ChartProposalFixture F { get; } = new();
        public FakeAppLogger Logger { get; } = new();
        public FaultingPlanner Planner { get; }
        public ChartProposalHost Host { get; }

        public ChartProposalRequest Request() =>
            new(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision())
            {
                Operations = [new AddEventStep(new ChartArrangementTarget(0, F.Arrangement.Name), At(24), ["E3"])]
            };

        public ChartProposal Hold()
        {
            var verdict = Host.Propose(F.Project, Request());
            Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
            return verdict.Proposal!;
        }
    }

    // Plans like the app's own add-event step; throws once armed by hand (a held proposal), or, for a dry run, on every
    // call after the check's, so the check passes and the preview is what meets the fault.
    private sealed class FaultingPlanner(Exception fault, bool throwAfterCheck) : IChartOperationStepPlanner
    {
        private readonly AddEventStepPlanner _inner = new();
        private int _calls;

        public bool Armed { get; set; }
        public Type StepType => _inner.StepType;

        public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
        {
            if (Armed || (throwAfterCheck && _calls++ > 0)) throw fault;
            return _inner.Plan(project, step);
        }
    }
}
