using System.Text.Json;
using DotCharter.Mcp;
using DotCharter.Mcp.Tools;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Each chart step decodes straight into its own contract. The JSON clients sent before the move still decodes
///     to the same plan wherever <c>op</c> stands, and an unknown op, a missing op, a missing field and a field the step
///     does not take give the same errors as before, word for word.
/// </summary>
public sealed class McpStepDecodeTests
{
    private const string Hint = "; " + McpJson.ReloadHint;

    // Sample steps as clients write them, each once with op first and once with op last.
    private static readonly (object OpFirst, object OpLast)[] Samples =
    [
        (new { op = "addMeasures", count = 2, atStart = false }, new { count = 2, atStart = false, op = "addMeasures" }),
        (new { op = "setTempo", fromMeasure = 1, toMeasure = 2, bpm = 100.0 }, new { fromMeasure = 1, toMeasure = 2, bpm = 100.0, op = "setTempo" }),
        (new { op = "moveGrid", offsetMs = 10.0 }, new { offsetMs = 10.0, op = "moveGrid" }),
        (new { op = "addSilence", seconds = 1.5, atStart = true }, new { seconds = 1.5, atStart = true, op = "addSilence" }),
        (new { op = "addSection", arrangement = new { arrangement = 0, arrangementName = "Lead" }, at = "1.1", name = "verse" },
            new { arrangement = new { arrangement = 0, arrangementName = "Lead" }, at = "1.1", name = "verse", op = "addSection" }),
        (new { op = "setSongMetadata", title = "T", year = "1999" }, new { title = "T", year = "1999", op = "setSongMetadata" })
    ];

    [Fact]
    public async Task Sample_steps_decode_to_the_same_plan_wherever_op_stands()
    {
        await using var rig = await McpTestRig.StartAsync();
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();

        foreach (var (first, last) in Samples)
        {
            var (a, aError) = await rig.CallAsync("propose_steps", new { projectRevision = revision, steps = new[] { first }, dryRun = true });
            var (b, _) = await rig.CallAsync("propose_steps", new { projectRevision = revision, steps = new[] { last }, dryRun = true });
            Assert.False(aError, a);
            Assert.Equal(a, b);
        }
    }

    [Fact]
    public async Task Malformed_steps_give_the_errors_they_always_gave()
    {
        await using var rig = await McpTestRig.StartAsync();
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();

        async Task<string> Error(object step)
        {
            var (text, isError) = await rig.CallAsync("propose_steps", new { projectRevision = revision, steps = new[] { new { op = "addMeasures", count = 1, atStart = false }, step } });
            Assert.True(isError, text);
            return text;
        }

        Assert.Equal("malformed arguments: The JSON value could not be converted to DotCharter.Mcp.Tools.OperationStepArg. Path: $.steps[1].op | LineNumber: 0 | BytePositionInLine: 109." + Hint,
            await Error(new { op = "bogusStep", count = 1 }));
        Assert.Equal("malformed arguments: JSON deserialization for type 'DotCharter.Mcp.Tools.OperationStepArg' was missing required properties including: 'op'. (at $.steps[1])" + Hint,
            await Error(new { count = 1, atStart = true }));
        Assert.Equal("malformed arguments: The JSON value could not be converted to DotCharter.Mcp.Tools.OperationStepArg. Path: $.steps[1].op | LineNumber: 0 | BytePositionInLine: 102." + Hint,
            await Error(new { op = (string?)null, count = 1 }));
        Assert.Equal("step 2 (setTempo): the step needs bpm; expected shape: {\"op\":\"setTempo\",\"fromMeasure\":2,\"toMeasure\":3,\"bpm\":120}",
            await Error(new { op = "setTempo", fromMeasure = 1, toMeasure = 1 }));
        Assert.Equal("step 2 (moveGrid): step MoveGrid takes only offsetMs, firstMeasureAtMs; expected shape: {\"op\":\"moveGrid\",\"offsetMs\":100}",
            await Error(new { op = "moveGrid", offsetMs = 10.0, bpm = 90.0 }));
        Assert.Equal("malformed arguments: The JSON value could not be converted to DotCharter.Mcp.Tools.OperationStepArg. Path: $.steps[1].count | LineNumber: 0 | BytePositionInLine: 125." + Hint +
            "; step 2 (addMeasures) expected shape: {\"op\":\"addMeasures\",\"count\":2,\"atStart\":true}",
            await Error(new { op = "addMeasures", count = "two", atStart = false }));
    }

    [Fact]
    public void Every_op_has_its_own_contract_whose_fields_match_the_flat_shape()
    {
        var flat = typeof(StepSchema).GetConstructors().OrderByDescending(c => c.GetParameters().Length).First().GetParameters()
            .ToDictionary(p => p.Name!, p => p.ParameterType);

        Assert.Equal(McpStepCatalog.Ops.Count, McpStepCatalog.Ops.Select(op => McpStepCatalog.Of(op).Contract).Distinct().Count());
        foreach (var op in McpStepCatalog.Ops)
        {
            var contract = McpStepCatalog.Of(op).Contract;
            Assert.Equal(op, McpStepCatalog.OpOf(contract));
            var decoded = JsonSerializer.Deserialize<ChartStepArg>($"{{\"op\":\"{McpStepCatalog.Spell(op)}\"}}", McpJson.Options);
            Assert.IsType(contract, decoded);
            foreach (var p in contract.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First().GetParameters())
                Assert.True(flat.TryGetValue(p.Name!, out var type) && type == p.ParameterType, $"{op}.{p.Name}");
        }
    }
}
