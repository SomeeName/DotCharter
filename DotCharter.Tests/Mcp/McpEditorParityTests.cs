using System.Text.RegularExpressions;
using DotCharter.Mcp.Tools;
using DotCharter.UI.Input;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Keeps the MCP able to do what a charter can do in the editor. Every editor command, read from the editor's own
///     registries (the keybind settings, the timeline context menu, the command palette that mirrors the shell menus),
///     must sit in exactly one of three lists: mapped to the MCP step or tool that does the same edit, an exception that
///     changes no chart (view, navigation, playback, selection, app files) with its reason, or a gap the MCP cannot do
///     yet with the sub-issue that will add it. The gap list only shrinks.
///     <para>
///         The command palette needs a live main window view model to build, so its ids are read from its source, as
///         <c>CommandPaletteCoverageTests</c> does. The keybinds and the context menu are read at run time. A keybind the
///         palette lists under its own id is covered by that id, so only the keybinds the palette leaves out appear here,
///         as <c>key.Name</c>. A context-menu row that calls an action directly instead of a palette id appears as
///         <c>ctx.Name</c>, after the action it calls.
///     </para>
/// </summary>
public sealed partial class McpEditorParityTests
{
    /// <summary>The number of gaps. Lower it as gaps close, never raise it.</summary>
    private const int GapCeiling = 0;

    /// <summary>The sub-issues of the MCP parity epic a gap may name.</summary>
    private static readonly HashSet<int> GapIssues = [1287, 1288, 1289, 1290, 1291, 1292, 1294];

    private const string HowToFix =
        "Add it to Mapped (id -> MCP step op or tool name) when the MCP can do it, to Exceptions with a one-line reason " +
        "when it changes no chart. Gaps only shrink: a new chart-changing command ships with its MCP step. " +
        "See docs/agents/services/mcp.md.";

    [Fact]
    public void Every_editor_command_is_mapped_excepted_or_a_listed_gap()
    {
        var unlisted = EditorCommands().Where(id => !IsListed(id)).Order(StringComparer.Ordinal).ToList();

        Assert.True(unlisted.Count == 0,
            $"Editor commands the MCP parity lists do not name: {string.Join(", ", unlisted)}. {HowToFix}");
    }

    [Fact]
    public async Task Every_mapping_names_a_real_mcp_step_or_tool()
    {
        await using var rig = await McpTestRig.StartAsync();
        var known = McpStepCatalog.Ops.Select(McpStepCatalog.Spell).Concat(rig.Server.ToolNames).ToHashSet(StringComparer.Ordinal);

        var missing = Mapped.Where(m => !known.Contains(m.Value)).Select(m => $"{m.Key} -> {m.Value}").ToList();

        Assert.True(missing.Count == 0,
            $"Mapped to an MCP step or tool that does not exist: {string.Join(", ", missing)}. " +
            "Use an op from list_operations or a propose_* tool name, or move the command to Gaps.");
    }

    [Fact]
    public void Every_listed_id_is_still_an_editor_command_and_sits_in_one_list()
    {
        var commands = EditorCommands();
        var listed = Mapped.Keys.Concat(Exceptions.Keys).Concat(Gaps.Keys).ToList();

        var stale = listed.Where(id => !commands.Contains(id)).ToList();
        var twice = listed.GroupBy(id => id, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToList();

        Assert.True(stale.Count == 0, $"Listed ids no editor command has any more (drop them): {string.Join(", ", stale)}");
        Assert.True(twice.Count == 0, $"Ids in more than one list: {string.Join(", ", twice)}");
        Assert.All(Exceptions, e => Assert.False(string.IsNullOrWhiteSpace(e.Value), e.Key));
    }

    [Fact]
    public void The_gap_list_only_shrinks_and_names_an_epic_sub_issue()
    {
        var wrongIssue = Gaps.Where(g => !GapIssues.Contains(g.Value)).Select(g => $"{g.Key} -> #{g.Value}").ToList();

        Assert.True(wrongIssue.Count == 0, $"Gaps must name a sub-issue of the MCP parity epic: {string.Join(", ", wrongIssue)}");
        Assert.True(Gaps.Count <= GapCeiling,
            $"{Gaps.Count} gaps, ceiling {GapCeiling}: a new chart-changing command ships with its MCP step, it does not join Gaps.");
        Assert.True(Gaps.Count >= GapCeiling, $"{Gaps.Count} gaps, ceiling {GapCeiling}: lower GapCeiling to {Gaps.Count}.");
    }

    [Fact]
    public void Every_command_source_is_read()
    {
        Assert.True(PaletteIds().Count > 150, "the command palette source scan found too few ids");
        Assert.Contains("tools.refret", ContextMenuIds());
        Assert.Contains("ctx.AddNoteHere", ContextMenuIds());
        Assert.Contains("key.SeekLeft", KeybindIds());
    }

    private static bool IsListed(string id) => Mapped.ContainsKey(id) || Exceptions.ContainsKey(id) || Gaps.ContainsKey(id);

    private static HashSet<string> EditorCommands() =>
        [.. PaletteIds().Concat(KeybindIds()).Concat(ContextMenuIds())];

    private static string PaletteSource() =>
        UiSourceTree.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "DotCharter.UI", "ViewModels", "CommandPalette", "CommandCatalog.cs"));

    /// <summary>Every command palette id: the first argument of each entry factory, <c>("area.verb"</c>.</summary>
    private static HashSet<string> PaletteIds() =>
        [.. PaletteIdPattern().Matches(PaletteSource()).Select(m => m.Groups["id"].Value)];

    /// <summary>The keybind settings the palette does not list under its own id.</summary>
    private static HashSet<string> KeybindIds()
    {
        var inPalette = PaletteKeybindPattern().Matches(PaletteSource()).Select(m => m.Groups["name"].Value).ToHashSet(StringComparer.Ordinal);
        return
        [
            .. typeof(KeybindConfig).GetProperties()
                .Where(p => p.PropertyType == typeof(KeyChord) && !inPalette.Contains(p.Name))
                .Select(p => "key." + p.Name)
        ];
    }

    /// <summary>
    ///     Builds the three timeline context menus with recording actions and runs every row: a row that runs a palette
    ///     id reports that id, a row that calls an action directly reports <c>ctx.</c> and the action's name.
    /// </summary>
    private static HashSet<string> ContextMenuIds()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        Action Named(string name) => () => ids.Add("ctx." + name);
        var actions = new TimelineContextMenuActions(
            Named("DeleteSelection"), Named("DuplicateSelection"), Named("OpenInInspector"), _ => ids.Add("ctx.SetFret"),
            Named("AddHandShape"), Named("AddFhpAnchor"), Named("AddNoteHere"), Named("Paste"), Named("SelectAllInView"),
            Named("AddEventAtTime"), id => ids.Add(id), id =>
            {
                ids.Add(id);
                return KeyChord.None;
            }, _ => true, 2, 1, _ => "unavailable");

        Run(TimelineContextMenuBuilder.ForSound(actions));
        Run(TimelineContextMenuBuilder.ForEmptyHighway(actions));
        Run(TimelineContextMenuBuilder.ForHandShape(Named("GripsFromHeldNotes"), Named("HandShapesFromLetRing"), null));
        return ids;
    }

    private static void Run(IEnumerable<TimelineMenuItem> items)
    {
        foreach (var item in items)
        {
            item.Invoke?.Invoke();
            if (item.Children is { } children) Run(children);
        }
    }

    [GeneratedRegex(@"\(\s*""(?<id>[a-z]+\.[A-Za-z0-9]+)""")]
    private static partial Regex PaletteIdPattern();

    [GeneratedRegex(@"\(\) => k\.(?<name>\w+)\)")]
    private static partial Regex PaletteKeybindPattern();
}
