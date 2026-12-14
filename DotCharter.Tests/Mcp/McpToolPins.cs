using System.Globalization;
using System.Text.Json;
using DotCharter.Mcp.ToolGroups;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     The pinned tool list, one file per tool group in <c>DotCharter.Tests/Mcp/ToolGroups/</c> (named as in
///     <see cref="McpToolGroups.All" />), so a new tool touches only its group's pin file. A file holds one row per tool
///     in list order: the name, <c>read</c> or <c>change</c>, <c>chart</c> (refused while no chart is open) or <c>any</c>,
///     the tool's own byte budget (its listing as JSON may not pass it) and a minimal call's arguments as JSON. The group's
///     cap is the sum of its rows, so two tools changed on different branches edit different lines. Lines starting with <c>#</c> are comments.
/// </summary>
internal static class McpToolPins
{
    private static readonly Lazy<IReadOnlyList<PinnedGroup>> Loaded = new(Load);

    /// <summary>The folder of the pin files.</summary>
    public static string Folder => Path.Combine(TestPaths.RepoRoot(), "DotCharter.Tests", "Mcp", "ToolGroups");

    /// <summary>Every group's pins, in the order the tool list shows the groups.</summary>
    public static IReadOnlyList<PinnedGroup> Groups => Loaded.Value;

    /// <summary>Every pinned tool, in list order.</summary>
    public static IEnumerable<PinnedTool> Tools => Groups.SelectMany(g => g.Tools);

    private static IReadOnlyList<PinnedGroup> Load() => [.. McpToolGroups.All.Select(g => Parse(g.Name, File.ReadAllLines(Path.Combine(Folder, g.Name + ".txt"))))];

    /// <summary>Reads one pin file's lines; the group's budget is the sum of its tools' budgets.</summary>
    internal static PinnedGroup Parse(string group, IEnumerable<string> lines)
    {
        var tools = new List<PinnedTool>();
        foreach (var line in lines.Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')))
        {
            var parts = line.Split(' ', 5, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 5 || parts[1] is not ("read" or "change") || parts[2] is not ("chart" or "any") || !int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out var budget) || budget <= 0)
                throw new FormatException($"{group}.txt: \"{line}\" is not \"name read|change chart|any budgetBytes {{arguments}}\"");
            tools.Add(new PinnedTool(parts[0], parts[1] == "read", parts[2] == "chart", JsonSerializer.Deserialize<JsonElement>(parts[4]), budget));
        }

        return new PinnedGroup(group, tools);
    }
}

/// <summary>One tool group's pins: its tools in list order; its byte cap is the sum of theirs.</summary>
internal sealed record PinnedGroup(string Name, IReadOnlyList<PinnedTool> Tools)
{
    /// <summary>The most bytes the group's tools may take together.</summary>
    public int BudgetBytes => Tools.Sum(t => t.BudgetBytes);
}

/// <summary>One pinned tool: whether it is read-only, whether it needs an open chart, a minimal call's arguments and its byte budget.</summary>
internal sealed record PinnedTool(string Name, bool ReadOnly, bool NeedsChart, JsonElement Args, int BudgetBytes);
