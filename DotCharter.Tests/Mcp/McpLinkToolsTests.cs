using System.Text.Json;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1177: the link tools over a real MCP client. The chart is the proposal fixture's Lead, a Rhythm copied from it
///     (every measure plays the same) and a Bass that may not share links with either.
/// </summary>
public sealed class McpLinkToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };
    private static readonly object Rhythm = new { arrangement = 1, arrangementName = "Rhythm" };

    [Fact]
    public async Task Find_link_suggestions_lists_runs_shared_by_lead_and_rhythm_and_never_mixes_in_the_bass()
    {
        await using var rig = await McpTestRig.StartAsync(Fixture());
        var revision = rig.Fixture.Project.GetRevision();

        var result = await rig.ReadAsync("find_link_suggestions");

        var rows = result.GetProperty("suggestions").EnumerateArray().ToList();
        Assert.NotEmpty(rows);
        var runs = rows.SelectMany(r => r.GetProperty("runs").EnumerateArray()).ToList();
        Assert.Contains(runs, r => r.GetProperty("arrangement").GetInt32() == 1);
        // The Bass repeats inside itself, but no suggestion mixes it with a guitar part.
        Assert.All(rows, r => Assert.True(r.GetProperty("runs").EnumerateArray().Select(x => x.GetProperty("arrangement").GetInt32() == 2).Distinct().Count() == 1,
            r.ToString()));
        Assert.All(runs, r => Assert.True(r.GetProperty("fromMeasure").GetInt32() <= r.GetProperty("toMeasure").GetInt32()));
        Assert.Equal(revision, result.GetProperty("projectRevision").GetInt64());
        Assert.Equal(revision, rig.Fixture.Project.GetRevision());
        Assert.Empty(rig.Fixture.Project.LinkGroups);
    }

    [Fact]
    public async Task A_create_link_step_is_held_then_applied_and_get_link_groups_reads_it_back()
    {
        await using var rig = await McpTestRig.StartAsync(Fixture());
        var project = rig.Fixture.Project;

        var held = await rig.ReadAsync("propose_steps", new
        {
            projectRevision = project.GetRevision(),
            steps = new[]
            {
                new
                {
                    op = "createLink", name = "Riff",
                    runs = new[]
                    {
                        new { arrangement = 0, arrangementName = "Lead", fromMeasure = 1, toMeasure = 1 },
                        new { arrangement = 1, arrangementName = "Rhythm", fromMeasure = 1, toMeasure = 1 }
                    }
                }
            }
        });

        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Empty(project.LinkGroups);
        var id = held.GetProperty("id").GetString()!;
        Assert.Equal(ChartProposalApplyResult.Applied, rig.Fixture.Host.Apply(id, project, rig.Fixture.History));

        var groups = await rig.ReadAsync("get_link_groups");
        var group = Assert.Single(groups.GetProperty("groups").EnumerateArray());
        Assert.Equal("Riff", group.GetProperty("name").GetString());
        Assert.Equal(project.LinkGroups[0].Id, group.GetProperty("groupId").GetString());
        Assert.Equal([(0, 1, 1), (1, 1, 1)], group.GetProperty("placements").EnumerateArray()
            .Select(p => (p.GetProperty("arrangement").GetInt32(), p.GetProperty("fromMeasure").GetInt32(), p.GetProperty("toMeasure").GetInt32())));
    }

    [Fact]
    public async Task Link_steps_refuse_the_bass_a_stale_revision_and_fields_they_do_not_take()
    {
        await using var rig = await McpTestRig.StartAsync(Fixture());
        var revision = rig.Fixture.Project.GetRevision();
        static object Create(long quoted, string other, int index) => new
        {
            projectRevision = quoted,
            steps = new[]
            {
                new
                {
                    op = "createLink",
                    runs = new[]
                    {
                        new { arrangement = 0, arrangementName = "Lead", fromMeasure = 3, toMeasure = 3 },
                        new { arrangement = index, arrangementName = other, fromMeasure = 3, toMeasure = 3 }
                    }
                }
            }
        };

        var bass = await rig.ReadAsync("propose_steps", Create(revision, "Bass", 2));
        var stale = await rig.ReadAsync("propose_steps", Create(revision - 1, "Rhythm", 1));
        var (mixed, isError) = await rig.CallAsync("propose_steps", new
        {
            projectRevision = revision,
            steps = new[] { new { op = "splitLinkGroup", group = "A", groupId = "x", name = "Hook" } }
        });
        var (offGrid, offGridError) = await rig.CallAsync("propose_steps", new
        {
            projectRevision = revision,
            steps = new[] { new { op = "linkAll", arrangements = new[] { Lead, Rhythm }, runs = Array.Empty<object>() } }
        });

        Assert.Equal(ChartProposalRejectionCodes.StepFailed, Code(bass));
        Assert.Equal(ChartProposalRejectionCodes.StaleRevision, Code(stale));
        Assert.True(isError);
        Assert.Contains("takes only group, groupId", mixed, StringComparison.Ordinal);
        Assert.True(offGridError);
        Assert.Contains("takes only arrangements", offGrid, StringComparison.Ordinal);
        Assert.Empty(rig.Fixture.Project.LinkGroups);
    }

    private static string? Code(JsonElement verdict)
    {
        Assert.Equal("rejected", verdict.GetProperty("status").GetString());
        return verdict.GetProperty("rejections")[0].GetProperty("code").GetString();
    }

    private static ChartProposalFixture Fixture()
    {
        var fixture = new ChartProposalFixture();
        var rhythm = ChartProjectCloner.CloneArrangement(fixture.Arrangement);
        rhythm.Name = "Rhythm";
        fixture.Project.Arrangements.Add(rhythm);
        var bass = ChartProjectCloner.CloneArrangement(fixture.Arrangement);
        bass.Name = "Bass";
        bass.ArrangementType = ArrangementType.Bass;
        fixture.Project.Arrangements.Add(bass);
        fixture.Project.MarkEdited();
        return fixture;
    }
}
