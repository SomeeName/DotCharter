using System.Text.RegularExpressions;
using DotCharter.Mcp.Tools;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1181 over a real MCP client: the chord steps of <c>propose_steps</c>, the <c>list_operations</c> tool made from
///     the registry, and the charter-operation list in <c>docs/agents/services/mcp.md</c>, where every row is a tool, a
///     step or marked as left out on purpose.
/// </summary>
public sealed partial class McpChordStepToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task Chord_steps_are_proposed_by_measure_and_a_field_of_another_step_is_refused()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var before = fixture.Snapshot();
        var chords = fixture.Level.Chords.Count;

        // Measure 3 is beats 8 to 11: the C5 chords at 8 and 10.
        var split = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "splitChords", arrangement = Lead, fromMeasure = 3, toMeasure = 3 }));
        var names = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "removeDoubleStopNames" }));
        var (noBig, noBigError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "powerChord", arrangement = Lead, fromMeasure = 6, toMeasure = 6 }));
        var (mixed, mixedError) = await rig.CallAsync("propose_steps",
            Steps(revision, new { op = "splitChords", arrangement = Lead, fromMeasure = 3, toMeasure = 3, count = 2 }));
        var (offGrid, offGridError) = await rig.CallAsync("propose_steps",
            Steps(revision, new { op = "mergeIntoChords", arrangement = Lead, fromMeasure = 3, toMeasure = 99 }));

        Assert.True(split.GetProperty("status").GetString() == "held", split.ToString());
        Assert.Equal(2, split.GetProperty("changes").GetInt32());
        Assert.Equal(ChartProposalRejectionCodes.NoChange, names.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(noBigError, noBig);
        Assert.Contains("needs big", noBig, StringComparison.Ordinal);
        Assert.True(mixedError, mixed);
        Assert.Contains("takes only arrangement, level, fromMeasure, toMeasure", mixed, StringComparison.Ordinal);
        Assert.True(offGridError, offGrid);
        Assert.Contains("not on the grid", offGrid, StringComparison.Ordinal);
        Assert.Equal(before, fixture.Snapshot());
        Assert.Equal(chords, fixture.Level.Chords.Count);
    }

    [Fact]
    public async Task List_operations_lists_every_registered_step_with_its_fields_and_refusals()
    {
        await using var rig = await McpTestRig.StartAsync();
        rig.Chart.Project = null;

        var list = await rig.ReadAsync("list_operations");

        var rows = await rig.ReadListAsync("list_operations", "operations");
        var registry = ChartOperationRegistry.Default.Describe();
        Assert.Equal(registry.Select(r => r.Op), rows.Select(r => r.GetProperty("step").GetString()));
        Assert.Equal(McpStepCatalog.Ops.Select(McpStepCatalog.Spell).Order(), rows.Select(r => r.GetProperty("op").GetString()).Order());
        foreach (var (row, info) in rows.Zip(registry))
        {
            Assert.Equal(info.Description, row.GetProperty("description").GetString());
            Assert.Equal(info.Refusals, row.GetProperty("refusals").EnumerateArray().Select(c => c.GetString()));
        }

        var power = rows.Single(r => r.GetProperty("op").GetString() == "powerChord");
        Assert.Equal(["arrangement", "level", "fromMeasure", "toMeasure", "big"], power.GetProperty("fields").EnumerateArray().Select(f => f.GetString()));
        Assert.Contains(ChartProposalRejectionCodes.StaleRevision, list.GetProperty("commonRefusals").EnumerateArray().Select(c => c.GetString()));
    }

    /// <summary>The server's step table and the registry name the same step types, and every field is one a step can be given.</summary>
    [Fact]
    public void The_step_table_matches_the_registry_and_names_only_real_fields()
    {
        var given = McpStepCatalog.WireFields;

        Assert.Equal(Enum.GetValues<OperationStepOp>(), McpStepCatalog.Ops);
        Assert.Equal(ChartOperationRegistry.Default.StepTypes.OrderBy(t => t.Name), McpStepCatalog.Ops.Select(op => McpStepCatalog.Of(op).StepType).OrderBy(t => t.Name));
        Assert.All(McpStepCatalog.Ops, op => Assert.All(McpStepCatalog.Of(op).Fields, f => Assert.Contains(f, given)));
    }

    /// <summary>
    ///     The design pass of epic #1175 lists every charter operation in mcp.md § Charter operations. Each row names the
    ///     tools or steps that cover it, or starts with "Left out:" and a reason; every step on the list appears in a row.
    /// </summary>
    [Fact]
    public void Every_charter_operation_in_mcp_md_is_a_tool_a_step_or_left_out_on_purpose()
    {
        var text = File.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "docs", "agents", "services", "mcp.md"));
        var start = text.IndexOf("## Charter operations", StringComparison.Ordinal);
        Assert.True(start >= 0, "mcp.md has no \"## Charter operations\" section");
        var end = text.IndexOf("\n## ", start + 3, StringComparison.Ordinal);
        var rows = text[start..(end < 0 ? text.Length : end)].Split('\n')
            .Where(l => l.StartsWith("| ", StringComparison.Ordinal) && !l.StartsWith("| Operation", StringComparison.Ordinal))
            .Select(l => l.Split('|', StringSplitOptions.TrimEntries))
            .ToList();
        var steps = McpStepCatalog.Ops.Select(McpStepCatalog.Spell).ToHashSet(StringComparer.Ordinal);
        var known = steps.Concat(DotCharterMcpServerTests.PinnedTools).ToHashSet(StringComparer.Ordinal);

        Assert.True(rows.Count >= 30, $"only {rows.Count} operations listed");
        var offenders = new List<string>();
        var named = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var cover = row[2];
            if (cover.StartsWith("Left out:", StringComparison.Ordinal))
            {
                if (cover.Length < "Left out: x".Length) offenders.Add($"{row[1]}: left out with no reason");
                continue;
            }

            var tokens = Backticked().Matches(cover).Select(m => m.Groups[1].Value).ToList();
            if (tokens.Count == 0) offenders.Add($"{row[1]}: names no tool or step and is not left out");
            offenders.AddRange(tokens.Where(t => !known.Contains(t)).Select(t => $"{row[1]}: `{t}` is neither a tool nor a step"));
            named.UnionWith(tokens);
        }

        offenders.AddRange(steps.Where(s => !named.Contains(s)).Select(s => $"step `{s}` is in no row"));
        Assert.True(offenders.Count == 0, string.Join("\n", offenders));
    }

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };

    [GeneratedRegex("`([A-Za-z_]+)`")]
    private static partial Regex Backticked();
}
