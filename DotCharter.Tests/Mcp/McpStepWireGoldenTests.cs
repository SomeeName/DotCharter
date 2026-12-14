using System.Text;
using System.Text.Json;
using DotCharter.Mcp.Tools;
using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1669: the chart steps' wire format is frozen while their contracts move. The tool list (names, descriptions and
///     input schemas), <c>list_operations</c>, every <c>describe_op</c> answer and the dry run of every step's example
///     must match the golden file recorded before the move, byte for byte. Set <c>DOTCHARTER_RECORD_GOLDEN=1</c> to
///     write the file again, only when a wire change is meant.
/// </summary>
public sealed class McpStepWireGoldenTests
{
    private static readonly string GoldenPath = Path.Combine(TestPaths.RepoRoot(), "DotCharter.Tests", "Mcp", "Golden", "McpStepWire.golden.txt");

    [Fact]
    public async Task Step_catalog_tool_schemas_and_example_decodes_match_the_golden_file()
    {
        var actual = await RecordAsync();

        if (Environment.GetEnvironmentVariable("DOTCHARTER_RECORD_GOLDEN") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(GoldenPath)!);
            await File.WriteAllTextAsync(GoldenPath, actual, TestContext.Current.CancellationToken);
        }

        Assert.True(File.Exists(GoldenPath), $"no golden file at {GoldenPath}; record it with DOTCHARTER_RECORD_GOLDEN=1");
        var expected = (await File.ReadAllTextAsync(GoldenPath, TestContext.Current.CancellationToken)).ReplaceLineEndings("\n");
        var expectedLines = expected.Split('\n');
        var actualLines = actual.Split('\n');
        for (var i = 0; i < Math.Min(expectedLines.Length, actualLines.Length); i++)
            Assert.True(expectedLines[i] == actualLines[i], $"line {i + 1} differs\nexpected: {expectedLines[i]}\nactual:   {actualLines[i]}");
        Assert.Equal(expectedLines.Length, actualLines.Length);
    }

    private static async Task<string> RecordAsync()
    {
        await using var rig = await McpTestRig.StartAsync();
        var text = new StringBuilder();
        var tools = await rig.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
        foreach (var tool in tools.OrderBy(t => t.Name, StringComparer.Ordinal))
        {
            text.Append("tool\t").Append(tool.Name).Append('\t').Append(Line(tool.Description)).Append('\t')
                .Append(tool.ProtocolTool.InputSchema.GetRawText()).Append('\n');
        }

        text.Append("list_operations\t").Append((await rig.ReadAsync("list_operations")).GetRawText()).Append('\n');
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        foreach (var info in ChartOperationRegistry.Default.Describe())
        {
            var name = McpStepCatalog.Spell(McpStepCatalog.Ops.Single(o => McpStepCatalog.Of(o).StepType == info.StepType));
            var described = await rig.ReadAsync("describe_op", new { name });
            text.Append("describe_op\t").Append(name).Append('\t').Append(described.GetRawText()).Append('\n');
            var example = described.GetProperty("example");
            var (answer, isError) = await rig.CallAsync("propose_steps", new { projectRevision = revision, steps = new[] { example }, dryRun = true });
            text.Append("dry_run\t").Append(name).Append('\t').Append(isError).Append('\t').Append(Line(answer)).Append('\n');
        }

        return text.ToString();
    }

    private static string Line(string? text) => JsonSerializer.Serialize(text ?? "");
}
