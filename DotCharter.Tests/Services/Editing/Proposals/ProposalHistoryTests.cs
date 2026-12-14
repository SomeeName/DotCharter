using System.Xml.Linq;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.FretAnchors;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;
using DotCharter.Services.Parsing.Rscp;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1551 item 7: a finished proposal is noted in the project (applied, rejected, discarded or superseded, when and by
///     whom), the note survives a save and a load, an older project without it still opens, and the list keeps only the
///     newest <see cref="ProposalHistoryEntry.MaxEntries" />.
/// </summary>
public sealed class ProposalHistoryTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = Start;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Rig
    {
        public Rig()
        {
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
            Host = new ChartProposalHost(F.Fingering, new ChartQualityReporter(new ArrangementValidationService(new FakeAppLogger())),
                new FretAnchorGenerationService())
            {
                Clock = Time,
                ProjectChanged = () => Changed++
            };
        }

        public ChartProposalFixture F { get; } = new();
        public Clock Time { get; } = new();
        public int Changed { get; private set; }
        public ChartProposalHost Host { get; }
        public HistoryService History { get; }

        public ChartProposal Hold(ChartOperationStep step)
        {
            var verdict = Host.Propose(F.Project,
                new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = [step] });
            Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
            return verdict.Proposal!;
        }
    }

    [Fact]
    public void EachWayAProposalEnds_IsNoted_AndSurvivesASaveAndALoad()
    {
        var r = new Rig();
        var applied = r.Hold(new SetBookmarkStep(1, 1000));
        var rejected = r.Hold(new SetBookmarkStep(2, 2000));
        var discarded = r.Hold(new SetBookmarkStep(3, 3000));
        var superseded = r.Hold(new SetBookmarkStep(4, 4000));
        r.Time.Now = Start.AddMinutes(5);

        Assert.Equal(ChartProposalApplyResult.Applied, r.Host.Apply(applied.Id, r.F.Project, r.History));
        Assert.True(r.Host.Reject(rejected.Id, "no", r.F.Project));
        Assert.True(r.Host.Withdraw(Client, discarded.Id, r.F.Project));
        Assert.True(r.Host.Supersede(Client, superseded.Id, r.F.Project));

        var folder = Directory.CreateTempSubdirectory("dc-proposal-history-");
        try
        {
            var path = Path.Combine(folder.FullName, "song.dcproj");
            new RscpChartSerializer().Save(path, r.F.Project);
            var loaded = new RscpChartSerializer().Load(path).ProposalHistory;

            Assert.Equal([applied.Id, rejected.Id, discarded.Id, superseded.Id], loaded.Select(e => e.Id));
            Assert.Equal([ProposalOutcome.Applied, ProposalOutcome.Rejected, ProposalOutcome.Discarded, ProposalOutcome.Superseded],
                loaded.Select(e => e.Status));
            Assert.Equal([ProposalActor.Charter, ProposalActor.Charter, ProposalActor.Mcp, ProposalActor.Mcp], loaded.Select(e => e.By));
            Assert.All(loaded, e => Assert.Equal(Start, e.Created));
            Assert.All(loaded, e => Assert.Equal(Start.AddMinutes(5), e.At));
            Assert.All(loaded, e => Assert.Equal("steps: set-bookmark", e.Title));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void AnOlderProjectWithoutHistory_Loads_AndSavesWithoutOne()
    {
        var project = new ChartProject();
        var root = new XElement("root");
        RscpProposalHistory.Write(root, project);
        Assert.Empty(root.Elements());

        var folder = Directory.CreateTempSubdirectory("dc-proposal-history-old-");
        try
        {
            var path = Path.Combine(folder.FullName, "old.dcproj");
            new RscpChartSerializer().Save(path, project);
            Assert.DoesNotContain(RscpProposalHistory.RootElement, File.ReadAllText(path), StringComparison.Ordinal);
            Assert.Empty(new RscpChartSerializer().Load(path).ProposalHistory);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void AnEntryThisBuildCannotRead_IsDropped_AndTheRestLoad()
    {
        var node = XElement.Parse("""
            <dcProposalHistory>
              <dcProposal id="p1-abcd" title="steps: set-tempo" created="2026-12-01T10:00:00.0000000+00:00" status="applied" at="2026-12-01T10:01:00.0000000+00:00" by="charter" />
              <dcProposal id="p2-abcd" title="x" created="2026-12-01T10:00:00.0000000+00:00" status="exploded" at="2026-12-01T10:01:00.0000000+00:00" by="mcp" />
              <dcProposal title="no id" created="2026-12-01T10:00:00.0000000+00:00" status="rejected" at="2026-12-01T10:01:00.0000000+00:00" by="mcp" />
            </dcProposalHistory>
            """);
        var project = new ChartProject();

        RscpProposalHistory.Parse(node, project);

        var entry = Assert.Single(project.ProposalHistory);
        Assert.Equal(("p1-abcd", ProposalOutcome.Applied, ProposalActor.Charter), (entry.Id, entry.Status, entry.By));
    }

    [Fact]
    public void TheHistory_KeepsOnlyTheNewestEntries()
    {
        var project = new ChartProject();
        for (var i = 0; i < ProposalHistoryEntry.MaxEntries + 5; i++)
        {
            ProposalHistoryEntry.Record(project,
                new ProposalHistoryEntry($"p{i}", "t", Start, ProposalOutcome.Applied, Start, ProposalActor.Charter));
        }

        Assert.Equal(ProposalHistoryEntry.MaxEntries, project.ProposalHistory.Count);
        Assert.Equal("p5", project.ProposalHistory[0].Id);
        Assert.Equal($"p{ProposalHistoryEntry.MaxEntries + 4}", project.ProposalHistory[^1].Id);
    }

    [Fact]
    public void ANotedHistoryEntry_MarksTheProjectChanged_ButNotItsRevision()
    {
        var r = new Rig();
        var revision = r.F.Project.GetRevision();

        Assert.True(r.Host.Reject(r.Hold(new SetBookmarkStep(1, 1000)).Id, null, r.F.Project));
        Assert.Equal(1, r.Changed);
        Assert.True(r.Host.Withdraw(Client, r.Hold(new SetBookmarkStep(2, 2000)).Id, r.F.Project));
        Assert.Equal(2, r.Changed);
        Assert.True(r.Host.Supersede(Client, r.Hold(new SetBookmarkStep(3, 3000)).Id, r.F.Project));
        Assert.Equal(3, r.Changed);

        // A proposal ended without a project notes nothing, and a held proposal is not stale because of the notes.
        var held = r.Hold(new SetBookmarkStep(4, 4000));
        Assert.True(r.Host.Reject(r.Hold(new SetBookmarkStep(5, 5000)).Id));
        Assert.Equal(3, r.Changed);
        Assert.Equal(revision, r.F.Project.GetRevision());
        Assert.Null(r.Host.OutOfDateReason(held.Id, r.F.Project));
    }
}
