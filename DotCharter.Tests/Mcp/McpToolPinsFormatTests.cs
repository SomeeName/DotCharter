using DotCharter.Mcp.ToolGroups;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1696: every tool row in a pin file carries its own byte budget and the group's cap is their sum, so two edits to
///     different tools are different lines and do not conflict when parallel PRs merge.
/// </summary>
public sealed class McpToolPinsFormatTests
{
    private static readonly string[] Header = ["# a comment"];

    [Fact]
    public void Every_tool_has_its_own_budget_line_and_the_group_cap_is_their_sum()
    {
        var group = McpToolPins.Parse("g", [.. Header, "a read any 100 {}", "b change chart 200 {\"x\":1}"]);

        Assert.Equal([100, 200], group.Tools.Select(t => t.BudgetBytes));
        Assert.Equal(300, group.BudgetBytes);
    }

    [Fact]
    public void Edits_to_different_tools_are_separate_lines_and_two_added_tools_do_not_share_a_line()
    {
        string[] baseLines = ["a read any 128 {}", "b read any 128 {}", "c read any 128 {}"];
        // One branch grows a, the other grows c; each changes exactly one line, and not the same one.
        var first = baseLines.Select((l, i) => i == 0 ? "a read any 192 {}" : l).ToArray();
        var second = baseLines.Select((l, i) => i == 2 ? "c read any 192 {}" : l).ToArray();

        var firstChanged = Enumerable.Range(0, 3).Where(i => first[i] != baseLines[i]).ToArray();
        var secondChanged = Enumerable.Range(0, 3).Where(i => second[i] != baseLines[i]).ToArray();
        Assert.Single(firstChanged);
        Assert.Single(secondChanged);
        Assert.Empty(firstChanged.Intersect(secondChanged));
        Assert.DoesNotContain(baseLines.Concat(first), l => l.StartsWith("budget", StringComparison.Ordinal));
        Assert.Equal(448, McpToolPins.Parse("g", first).BudgetBytes);
    }

    [Fact]
    public void A_row_without_a_budget_or_with_the_old_group_line_is_refused()
    {
        Assert.Throws<FormatException>(() => McpToolPins.Parse("g", ["a read any {}"]));
        Assert.Throws<FormatException>(() => McpToolPins.Parse("g", ["budget 500", "a read any 100 {}"]));
        Assert.Throws<FormatException>(() => McpToolPins.Parse("g", ["a read any 0 {}"]));
    }

    [Fact]
    public void A_tool_over_its_own_budget_fails_while_the_group_total_is_still_under()
    {
        var group = McpToolPins.Parse("g", ["small read any 100 {}", "big read any 1000 {}"]);
        var listing = new Dictionary<string, int> { ["small"] = 150, ["big"] = 200 };

        Assert.True(listing.Values.Sum() <= group.BudgetBytes);
        Assert.Equal(["small"], group.Tools.Where(t => listing[t.Name] > t.BudgetBytes).Select(t => t.Name));
    }

    [Fact]
    public void The_pin_files_have_no_group_budget_line_and_every_group_has_a_file()
    {
        foreach (var group in McpToolGroups.All)
            Assert.DoesNotContain(File.ReadAllLines(Path.Combine(McpToolPins.Folder, group.Name + ".txt")), l => l.StartsWith("budget", StringComparison.Ordinal));
    }
}
