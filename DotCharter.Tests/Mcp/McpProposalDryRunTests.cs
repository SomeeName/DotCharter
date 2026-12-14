using System.Text.Json;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Over a real MCP client: a refused proposal answers with every problem at once, each spelled at its own
///     spot, and <c>dryRun: true</c> on any propose tool gives the same answer without holding anything.
/// </summary>
public sealed class McpProposalDryRunTests
{
    [Fact]
    public async Task A_structure_proposal_with_three_problems_lists_all_three_and_a_dry_run_gives_the_same_list()
    {
        await using var rig = await McpTestRig.StartAsync();
        var revision = rig.Fixture.Arrangement.GetRevision();
        object Body(bool dryRun) => new
        {
            arrangement = 0,
            arrangementName = "Lead",
            revision,
            changes = new object[]
            {
                new { op = "rename", kind = "phrase", from = "2.1", oldName = "nope", name = "bridge" },
                new { op = "add", kind = "phrase", to = "2.3+1/2", name = "bridge" },
                new { op = "add", kind = "section", to = "6.1", name = "not a section" }
            },
            dryRun
        };

        var dry = await rig.ReadAsync("propose_structure", Body(true));
        var listed = await rig.ReadAsync("list_proposals");
        var real = await rig.ReadAsync("propose_structure", Body(false));

        Assert.Equal("rejected", dry.GetProperty("status").GetString());
        Assert.True(dry.GetProperty("dryRun").GetBoolean());
        Assert.Equal(["2.1", "2.3+1/2", "6.1"], Rows(dry).Select(r => r.GetProperty("at").GetString()));
        Assert.Equal(Rows(real).Select(r => r.ToString()), Rows(dry).Select(r => r.ToString()));
        Assert.Equal(0, listed.GetProperty("proposals").GetArrayLength());
    }

    [Fact]
    public async Task A_good_proposal_in_a_dry_run_is_checked_with_no_id_and_nothing_is_held()
    {
        await using var rig = await McpTestRig.StartAsync();
        var projectRevision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var revision = rig.Fixture.Arrangement.GetRevision();

        var checkedOnly = await rig.ReadAsync("propose_structure", new
        {
            arrangement = 0,
            arrangementName = "Lead",
            revision,
            changes = new[] { new { op = "rename", kind = "phrase", from = "5.1", oldName = "verse", name = "chorus" } },
            dryRun = true
        });

        Assert.Equal("checked", checkedOnly.GetProperty("status").GetString());
        Assert.False(checkedOnly.TryGetProperty("id", out _), checkedOnly.ToString());
        Assert.Empty(rig.Fixture.Host.List());
        Assert.Equal(projectRevision, (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64());
        Assert.Equal(revision, rig.Fixture.Arrangement.GetRevision());
    }

    [Fact]
    public async Task Every_propose_tool_takes_dryRun()
    {
        await using var rig = await McpTestRig.StartAsync();

        var tools = await rig.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        var proposing = tools.Select(t => t.ProtocolTool).Where(t => t.Name.StartsWith("propose_", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(proposing);
        Assert.All(proposing, t => Assert.True(t.InputSchema.GetProperty("properties").TryGetProperty("dryRun", out _), t.Name));
    }

    [Fact]
    public async Task A_dry_run_of_a_hand_shape_split_says_which_template_and_fingers_each_part_gets()
    {
        await using var rig = await McpTestRig.StartAsync();
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var lead = new { arrangement = 0, arrangementName = "Lead" };

        var dry = await rig.ReadAsync("propose_steps", new
        {
            projectRevision = revision,
            steps = new[] { new { op = "splitHandShape", arrangement = lead, at = "3.1", splitAt = "3.3" } },
            dryRun = true
        });

        Assert.Equal("checked", dry.GetProperty("status").GetString());
        var change = dry.GetProperty("wouldChange").GetProperty("arrangements")[0];
        Assert.Equal("Lead", change.GetProperty("arrangementName").GetString());
        Assert.Equal(["3.1"], change.GetProperty("removedHandShapes").EnumerateArray().Select(h => h.GetProperty("start").GetString()));
        var parts = change.GetProperty("addedHandShapes").EnumerateArray().ToList();
        Assert.Equal(["3.1", "3.3"], parts.Select(h => h.GetProperty("start").GetString()));
        Assert.All(parts, h =>
        {
            Assert.False(string.IsNullOrEmpty(h.GetProperty("frets").GetString()), h.ToString());
            Assert.False(string.IsNullOrEmpty(h.GetProperty("fingers").GetString()), h.ToString());
        });
        Assert.Empty(rig.Fixture.Host.List());
    }

    [Fact]
    public async Task A_finding_row_names_the_finding_its_meaning_and_its_spot()
    {
        await using var rig = await McpTestRig.StartAsync();

        var answer = await rig.ReadAsync("propose_structure", new
        {
            arrangement = 0,
            arrangementName = "Lead",
            revision = rig.Fixture.Arrangement.GetRevision(),
            changes = new[] { new { op = "add", kind = "phrase", to = "8.1", name = "outro" } }
        });

        var row = Assert.Single(Rows(answer), r => r.GetProperty("finding").GetString() == "D03");
        Assert.Equal("8.1", row.GetProperty("at").GetString());
        Assert.Contains("spans no notes", row.GetProperty("meaning").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_finding_codes_explains_every_code_in_the_apps_own_words()
    {
        await using var rig = await McpTestRig.StartAsync();
        rig.Chart.Project = null;

        var codes = (await rig.ReadAsync("get_finding_codes")).GetProperty("codes").EnumerateArray().ToList();

        Assert.Equal(Enum.GetValues<ArrangementIssueType>().Select(t => t.GetCode()).Distinct().Count(), codes.Count);
        Assert.All(codes, c => Assert.False(string.IsNullOrWhiteSpace(c.GetProperty("meaning").GetString()), c.ToString()));
        var l07 = Assert.Single(codes, c => c.GetProperty("code").GetString() == "L07");
        Assert.DoesNotContain("{", l07.GetProperty("meaning").GetString(), StringComparison.Ordinal);
    }

    private static List<JsonElement> Rows(JsonElement answer) => [.. answer.GetProperty("rejections").EnumerateArray()];
}
