using System.Text.Json;
using DotCharter.Mcp.Tools;
using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1385 over a real MCP client: <c>describe_op</c> answers every registered step with its fields, refusal codes, what
///     it does and an example that <c>propose_steps</c> reads; a malformed step comes back with that example; and the tool
///     list stays small, so AI apps neither cut it off nor pay for it in every session.
/// </summary>
public sealed class McpDescribeOpToolsTests
{
    private const int DescriptionBudgetChars = 700;

    private const int StepsBudgetChars = 3_000;

    // What the server says when a step's fields do not fit it; a refusal about the chart (no such file, no such finding) is not one.
    private static readonly string[] ShapeFaults =
    [
        "malformed arguments", "the step needs", "takes only", "not both", "only one of them", "names exactly one", "is not a position",
        "not on the grid", "has beats", "is not a whole number"
    ];

    [Fact]
    public async Task Describe_op_answers_every_registered_step_with_an_example_propose_steps_reads()
    {
        await using var rig = await McpTestRig.StartAsync();
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();

        foreach (var info in ChartOperationRegistry.Default.Describe())
        {
            var op = McpStepCatalog.Ops.Single(o => McpStepCatalog.Of(o).StepType == info.StepType);
            var name = McpStepCatalog.Spell(op);
            var described = await rig.ReadAsync("describe_op", new { name });

            Assert.Equal(name, described.GetProperty("op").GetString());
            Assert.Equal(info.Description, described.GetProperty("description").GetString());
            Assert.False(string.IsNullOrWhiteSpace(described.GetProperty("detail").GetString()), name);
            Assert.Equal(McpStepCatalog.Of(op).Fields, described.GetProperty("fields").EnumerateArray().Select(f => f.GetString()));
            Assert.Equal(info.Refusals, described.GetProperty("refusals").EnumerateArray().Select(c => c.GetString()));
            var example = described.GetProperty("example");
            Assert.Equal(name, example.GetProperty("op").GetString());

            // The example passes the strict decode and the step's own field checks; what the chart then says about it is not a shape fault.
            var (text, isError) = await rig.CallAsync("propose_steps", new { projectRevision = revision, steps = new[] { example }, dryRun = true });
            Assert.False(isError && ShapeFaults.Any(f => text.Contains(f, StringComparison.Ordinal)), $"{name}: {text}");
        }
    }

    [Fact]
    public async Task Describe_op_refuses_an_unknown_name_with_the_step_names()
    {
        await using var rig = await McpTestRig.StartAsync();

        var (text, isError) = await rig.CallAsync("describe_op", new { name = "powerchord" });

        Assert.True(isError);
        Assert.Contains("powerChord", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_malformed_step_comes_back_with_the_example_of_that_step()
    {
        await using var rig = await McpTestRig.StartAsync();
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();

        // A field missing: the step is not read.
        var (missing, missingError) = await rig.CallAsync("propose_steps",
            new { projectRevision = revision, steps = new object[] { new { op = "setTempo", fromMeasure = 1, toMeasure = 1 } } });
        // A field no step has: the strict decode refuses it.
        var (unknown, unknownError) = await rig.CallAsync("propose_steps",
            new { projectRevision = revision, steps = new object[] { new { op = "addMeasures", count = 1, atStart = false }, new { op = "setTempo", tempo = 90 } } });
        // The planner's own malformed row: a setBeat that changes nothing.
        var row = await rig.ReadAsync("propose_steps",
            new { projectRevision = revision, steps = new object[] { new { op = "setBeat", measure = 2, beat = 1 } } });

        Assert.True(missingError);
        Assert.Contains("bpm", missing, StringComparison.Ordinal);
        Assert.Contains(McpStepExamples.Marker + McpStepExamples.Json(OperationStepOp.SetTempo), missing, StringComparison.Ordinal);
        Assert.True(unknownError);
        Assert.Contains(McpStepExamples.Marker + McpStepExamples.Json(OperationStepOp.SetTempo), unknown, StringComparison.Ordinal);
        var malformed = Assert.Single(row.GetProperty("rejections").EnumerateArray(), r => r.GetProperty("code").GetString() == ChartProposalRejectionCodes.Malformed);
        Assert.Equal("setBeat", malformed.GetProperty("example").GetProperty("op").GetString());
    }

    [Fact]
    public async Task The_tool_list_stays_small()
    {
        await using var rig = await McpTestRig.StartAsync();

        var tools = await rig.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
        var listing = tools.ToDictionary(t => t.Name, t => JsonSerializer.Serialize(t.ProtocolTool).Length + 1);

        // Each tool has its own budget on its row in its group's pin file (McpToolPins), so the list cannot grow unnoticed and a
        // changed tool raises only its own number. A tool's share is its listing (name, description, input schema) as JSON.
        foreach (var tool in McpToolPins.Tools)
            Assert.True(listing[tool.Name] <= tool.BudgetBytes, $"{tool.Name} is {listing[tool.Name]} bytes, over the {tool.BudgetBytes} on its row in its pin file");

        Assert.Equal(listing.Count, McpToolPins.Tools.Count());
        // propose_steps also lists every step's name; what each step takes is in describe_op.
        foreach (var tool in tools.Select(t => t.ProtocolTool).Where(t => t.Name != "propose_steps"))
            Assert.True(tool.Description!.Length <= DescriptionBudgetChars, $"{tool.Name}: {tool.Description.Length} chars");
        var steps = tools.Single(t => t.Name == "propose_steps").ProtocolTool.Description!;
        Assert.True(steps.Length <= StepsBudgetChars, $"propose_steps: {steps.Length} chars");
        Assert.Contains("describe_op", steps, StringComparison.Ordinal);
        Assert.All(McpStepCatalog.Ops, op => Assert.Contains(McpStepCatalog.Spell(op), steps, StringComparison.Ordinal));
    }
}
