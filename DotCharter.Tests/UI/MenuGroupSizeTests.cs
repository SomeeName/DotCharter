using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DotCharter.Tests.UI;

/// <summary>
///     The menu bar's groups stay small enough to scan (#1098). Tools used to put generating, fixing, the AI,
///     tones and the chart checks side by side; it is split into named groups now, and every command it ran
///     before the split is still a row somewhere in the bar.
/// </summary>
public sealed class MenuGroupSizeTests
{
    /// <summary>
    ///     The most rows one submenu may hold anywhere in the bar. Twelve rows of the bar's height still open
    ///     as one column that fits a 720 px screen without scrolling. Only the Edit menu's Technique and Chord
    ///     groups come near it: each is a fixed list of verbs looked up by name (one row per technique, one
    ///     per chord edit), with the shortcut beside it, so they sit at the cap and may not grow past it.
    /// </summary>
    public const int MaxRowsPerGroup = 12;

    /// <summary>
    ///     The tighter cap for the Tools menu's groups, the same ten its own top level already has
    ///     (<c>MainMenuLocalizationTests</c>). Tools is browsed rather than looked up, so its groups stay short
    ///     enough to read in a glance. The largest, Tools ▸ Generate, holds nine.
    /// </summary>
    public const int MaxRowsPerToolsGroup = 10;

    private static readonly XNamespace Ns = "https://github.com/avaloniaui";

    /// <summary>Every command the Tools menu ran on the day #1098 split it, nested rows included,
    /// less the rows removed on purpose: the AI chat (#1106) and the AI song tones (#1152).</summary>
    private static readonly string[] ToolsBefore1098 =
    [
        "FhpGeneration.GenerateFhpForScopeCommand", "EditCommands.GenerateHandShapeCommand", "EditCommands.GenerateArpeggioCommand",
        "EditCommands.GenerateHandShapesForArrangementCommand", "EditCommands.AcceptSuggestedHandShapesCommand", "EditCommands.AcceptSuggestedArpeggiosCommand",
        "ChordTools.ApplyHandShapeTemplateToChordsCommand", "EditCommands.GenerateStructureCommand", "ShellDialogs.OpenLevelGenerationCommand",
        "ShellDialogs.OpenQualityReportCommand", "ShellDialogs.FixChartCommand", "EditCommands.ApplyDlcBuilderFixesCommand",
        "EditCommands.RefretCommand", "EditCommands.RemoveDoubleStopChordNamesCommand", "EditCommands.SquashLevelsCommand",
        "EditCommands.PropagatePhraseCommand", "ChartEditor.LinkedMeasures.LinkIdenticalCommand", "ShellDialogs.OpenLinkGroupsCommand",
        "ShellDialogs.OpenToneDesignerCommand", "ToneRig.OpenPedalboardCommand",
        "ShellDialogs.OpenTunerCommand", "ShellDialogs.OpenShowlightsCommand", "ShellDialogs.OpenChartDiffCommand",
        "ShellDialogs.OpenBatchLintCommand",
    ];

    public static TheoryData<string> ToolsCommands() => [.. ToolsBefore1098];

    [Fact]
    public void NoMenuGroup_HoldsMoreRowsThanTheCap()
    {
        var groups = MainMenuSource.Document().Descendants(Ns + "MenuItem")
            .Where(e => !IsTopLevel(e) && e.Elements(Ns + "MenuItem").Any())
            .ToList();
        Assert.True(groups.Count >= 13, $"only {groups.Count} groups read from the bar");

        var over = groups
            .Select(g => (Name: Key(g), Rows: g.Elements(Ns + "MenuItem").Count()))
            .Where(g => g.Rows > MaxRowsPerGroup)
            .Select(g => $"{g.Name} ({g.Rows})")
            .ToList();
        Assert.True(over.Count == 0, $"menu groups over {MaxRowsPerGroup} rows: {string.Join(", ", over)}");
    }

    [Fact]
    public void NoToolsGroup_HoldsMoreRowsThanTheToolsCap()
    {
        var tools = MainMenuSource.Document().Descendants(Ns + "MenuItem").Single(e => Key(e) == "Menu_Tools");
        var over = tools.Elements(Ns + "MenuItem")
            .Where(g => g.Elements(Ns + "MenuItem").Count() > MaxRowsPerToolsGroup)
            .Select(g => $"{Key(g)} ({g.Elements(Ns + "MenuItem").Count()})")
            .ToList();
        Assert.True(over.Count == 0, $"Tools groups over {MaxRowsPerToolsGroup} rows: {string.Join(", ", over)}");
    }

    [Theory]
    [MemberData(nameof(ToolsCommands))]
    public void EveryCommandTheToolsMenuRanBeforeTheSplit_IsStillAMenuRow(string command)
    {
        var commands = MainMenuSource.Document().Descendants(Ns + "MenuItem")
            .Select(Command).Where(c => c.Length > 0).ToHashSet(StringComparer.Ordinal);
        Assert.True(commands.Count > 100, $"only {commands.Count} command rows read from the bar");
        Assert.Contains(command, commands);
    }

    [Fact]
    public void Tools_ReadsAsNamedGroups_WithTheChartChecksUnderInspect()
    {
        var tools = MainMenuSource.Document().Descendants(Ns + "MenuItem").Single(e => Key(e) == "Menu_Tools");
        var top = tools.Elements(Ns + "MenuItem").ToList();
        var groups = top.Where(e => e.Elements(Ns + "MenuItem").Any()).Select(Key).ToList();
        Assert.Equal(
            ["Menu_GroupGenerate", "Menu_GroupFixChart", "Menu_GroupRepeats", "Menu_GroupTones", "Menu_GroupInspect"],
            groups);

        var inspect = top.Single(e => Key(e) == "Menu_GroupInspect").Elements(Ns + "MenuItem").Select(Command);
        Assert.Equal(
            ["ShellDialogs.OpenQualityReportCommand", "ShellDialogs.OpenChartDiffCommand", "ShellDialogs.OpenBatchLintCommand"],
            inspect);
        Assert.True(top.Count <= 7, $"Tools shows {top.Count} rows at its top level");
    }

    private static bool IsTopLevel(XElement item) =>
        ((string?)item.Attribute("Classes") ?? "").Split(' ').Contains("FireMenuTop");

    private static string Key(XElement item) =>
        Regex.Match((string?)item.Attribute("Header") ?? "", @"Loc (\w+)").Groups[1].Value;

    private static string Command(XElement item) =>
        Regex.Match((string?)item.Attribute("Command") ?? "", @"\{Binding ([\w.]+)").Groups[1].Value;
}
