using System.Text.Json;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Revisions across an app restart (#1409). A restart is stood in for by starting a new revision run
///     (<see cref="ChartRevisionClock.StartRun" />, what a launch does) and a new MCP host over a reopened copy of the
///     same project. Revisions used to start at 0 in every run, so a revision read before the restart named different
///     content after it.
/// </summary>
[Collection(RevisionClockCollection.Name)]
public sealed class McpRevisionRestartTests
{
    private const string EarlierRun = "from before DotCharter restarted";

    [Fact]
    public async Task A_revision_from_before_a_restart_is_refused_and_never_handed_out_again()
    {
        // Run A: launched a second after the last revision this test process handed out.
        var launchA = DateTimeOffset.FromUnixTimeMilliseconds(ChartRevisionClock.Next() / ChartRevisionClock.PerMillisecond + 1000);
        ChartRevisionClock.StartRun(launchA);
        var fixtureA = new ChartProposalFixture();
        long[] old;
        await using (var rigA = await McpTestRig.StartAsync(fixtureA))
        {
            var before = await rigA.ReadAsync("get_project");
            Edit(fixtureA);
            var after = await rigA.ReadAsync("get_project");
            old = [.. Revisions(before), .. Revisions(after)];
        }

        // Run B: the app starts again two seconds later and opens the same project.
        ChartRevisionClock.StartRun(launchA.AddSeconds(2));
        var fixtureB = new ChartProposalFixture();
        fixtureB.Project.ProjectId = fixtureA.Project.ProjectId;
        await using var rigB = await McpTestRig.StartAsync(fixtureB);
        var now = await rigB.ReadAsync("get_project");
        Edit(fixtureB);
        var edited = await rigB.ReadAsync("get_project");

        var fresh = Revisions(now).Concat(Revisions(edited)).ToArray();
        Assert.All(fresh, revision => Assert.True(revision > old.Max(), $"revision {revision} of the new run is not above the old run's {old.Max()}"));
        Assert.Empty(fresh.Intersect(old));

        var oldProject = old[0];
        var oldLead = old[1];
        var steps = await rigB.ReadAsync("propose_steps", new { projectRevision = oldProject, steps = new[] { new { op = "lockBeatMap", locked = true } } });
        Assert.Contains(EarlierRun, Refusal(steps), StringComparison.Ordinal);

        var names = await rigB.ReadAsync("propose_chord_names", new
        {
            arrangement = 0,
            arrangementName = "Lead",
            revision = oldLead,
            chords = new[] { new { at = "3.1", frets = new[] { -1, 3, 5, 5, -1, -1 }, name = "C5" } }
        });
        Assert.Contains(EarlierRun, Refusal(names), StringComparison.Ordinal);

        var (changes, isError) = await rigB.CallAsync("get_changes", new { sinceRevision = oldProject });
        Assert.True(isError);
        Assert.Contains(EarlierRun, changes, StringComparison.Ordinal);
    }

    // What the history does for a committed edit to the lead arrangement.
    private static void Edit(ChartProposalFixture fixture)
    {
        fixture.Project.MarkEdited();
        fixture.Arrangement.MarkEdited();
    }

    // The project revision first, then each arrangement's.
    private static long[] Revisions(JsonElement project) =>
    [
        project.GetProperty("projectRevision").GetInt64(),
        .. project.GetProperty("arrangements").EnumerateArray().Select(a => a.GetProperty("revision").GetInt64())
    ];

    private static string Refusal(JsonElement verdict)
    {
        Assert.Equal("rejected", verdict.GetProperty("status").GetString());
        var first = verdict.GetProperty("rejections")[0];
        Assert.Equal(ChartProposalRejectionCodes.StaleRevision, first.GetProperty("code").GetString());
        return first.GetProperty("reason").GetString()!;
    }
}

/// <summary>
///     Tests that start a new revision run. Every chart revision read before the new run reads as one from before a
///     restart, so these run alone, after every parallel test.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class RevisionClockCollection
{
    public const string Name = "RevisionClock";
}
