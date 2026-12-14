using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Selection;
using DotCharter.UI.ViewModels.Shell;

namespace DotCharter.Tests.UI;

/// <summary>
///     The Tools menu in the order a chart is made (#491): Generate, Fix &amp; clean up, AI, Repeats,
///     Tones, then the Showlights editor and the two review rows. Regrouping moved 43 rows at once
///     (the Chords group to Edit, the two FHP rows into one), so every command the menu reached
///     before must still be reached from a menu, under the same palette id.
/// </summary>
public sealed class ToolsMenuWorkflowOrderTests
{
    private static readonly XNamespace Ns = "https://github.com/avaloniaui";

    /// <summary>
    ///     Every command bound under Tools BEFORE the regroup, as its markup named it, with the
    ///     palette id that runs the same command. Frozen: this is what the old menu reached, so it is
    ///     never edited to follow the menu.
    /// </summary>
    private static readonly (string Command, string? PaletteId)[] Before =
    [
        ("GenerateFhpCommand", "tools.generateFhp"),
        ("GenerateFhpForSelectionCommand", "tools.generateFhpForSelection"),
        ("EditCommands.GenerateHandShapeCommand", "tools.generateHandShape"),
        ("EditCommands.GenerateArpeggioCommand", "tools.generateArpeggio"),
        ("EditCommands.GenerateHandShapesForArrangementCommand", "tools.generateHandShapesArrangement"),
        ("EditCommands.AcceptSuggestedHandShapesCommand", "tools.acceptSuggestedHandShapes"),
        ("EditCommands.AcceptSuggestedArpeggiosCommand", "tools.acceptSuggestedArpeggios"),
        ("ChordTools.ApplyHandShapeTemplateToChordsCommand", "tools.applyHandShapeTemplate"),
        ("ChordTools.ConvertToPowerChordSmallCommand", "tools.powerChordSmall"),
        ("ChordTools.ConvertToPowerChordBigCommand", "tools.powerChordBig"),
        ("ChordTools.MergeNotesIntoChordCommand", "tools.mergeNotesIntoChord"),
        ("ChordTools.SplitChordsIntoNotesCommand", "tools.splitChordsIntoNotes"),
        ("ChordTools.ToggleOctaveFingeringCommand", "tools.toggleOctaveFingering"),
        ("ChordTools.TogglePowerChordFingeringCommand", "tools.togglePowerChordFingering"),
        ("ChordTools.MutedStrumsToChordCommand", "tools.mutedStrumsToChord"),
        ("ChordTools.ToggleGhostGemsCommand", "tools.toggleGhostGems"),
        ("ChordTools.TappedHarmonicCommand", "tools.tappedHarmonic"),
        ("ImproveChartCommand", "tools.improveChart"),
        ("AutoFixChartCommand", "tools.autoFixChart"),
        ("EditCommands.RemoveDoubleStopChordNamesCommand", "tools.removeDoubleStopNames"),
        ("EditCommands.RefretCommand", "tools.refret"),
        ("EditCommands.GenerateStructureCommand", "tools.generateStructure"),
        ("EditCommands.PropagatePhraseCommand", "tools.propagatePhrase"),
        // The palette's edit.linkIdentical calls the method, not this command, so no id is matched here.
        ("ChartEditor.LinkedMeasures.LinkIdenticalCommand", null),
        ("ShellDialogs.OpenLinkGroupsCommand", "tools.linkedMeasures"),
        ("ShellDialogs.OpenLevelGenerationCommand", "tools.generateLevels"),
        ("EditCommands.SquashLevelsCommand", "tools.squashLevels"),
        ("ShellDialogs.OpenTunerCommand", "tools.tuner"),
        ("ShellDialogs.OpenToneDesignerCommand", "tools.toneDesigner"),
        ("ToneRig.OpenPedalboardCommand", "tools.pedalboard"),
        ("StemSeparation.SeparateStemsCommand", "tools.separateStems"),
        ("ShellDialogs.OpenShowlightsCommand", "tools.showlights"),
        ("ShellDialogs.OpenQualityReportCommand", "tools.qualityReport"),
        ("ShellDialogs.OpenChartDiffCommand", "tools.chartDiff"),
        ("ShellDialogs.OpenBatchLintCommand", "tools.batchLint"),
    ];

    public static TheoryData<string, string?> ReachedBefore()
    {
        var data = new TheoryData<string, string?>();
        foreach (var (command, paletteId) in Before) data.Add(command, paletteId);
        return data;
    }

    /// <summary>
    ///     A command the regroup folded into another row: the two FHP generators run through the one
    ///     scope row, which picks between them.
    /// </summary>
    private static readonly Dictionary<string, string> FoldedInto = new(StringComparer.Ordinal)
    {
        ["GenerateFhpCommand"] = "FhpGeneration.GenerateFhpForScopeCommand",
        ["GenerateFhpForSelectionCommand"] = "FhpGeneration.GenerateFhpForScopeCommand",
        // #497: Improve chart and Auto-fix arrangements became the two groups of the one Fix chart dialog; the
        // palette ids stay and open it with their group ticked.
        ["ImproveChartCommand"] = "ShellDialogs.FixChartCommand",
        ["AutoFixChartCommand"] = "ShellDialogs.FixChartCommand",
    };

    [Theory]
    [MemberData(nameof(ReachedBefore))]
    public void EveryCommandToolsReachedBefore_IsStillReachedFromAMenu_UnderTheSamePaletteId(string command, string? paletteId)
    {
        var reached = MenuCommands(MainMenuSource.Document().Root!);
        Assert.True(reached.Count > 100, $"only {reached.Count} command rows read from the whole bar");

        var row = FoldedInto.GetValueOrDefault(command, command);
        Assert.True(reached.Contains(row), $"no menu row runs {row} any more — {command} lost its door");

        if (paletteId is null) return;
        var catalog = File.ReadAllText(Path.Combine(
            TestPaths.RepoRoot(), "DotCharter.UI", "ViewModels", "CommandPalette", "CommandCatalog.cs"));
        var tail = command.Split('.')[^1];
        Assert.Matches($@"""{Regex.Escape(paletteId)}"",[^;]*\b{Regex.Escape(tail)}\b", catalog);
    }

    [Fact]
    public void TheListOfWhatToolsReachedBefore_IsTheWholeOldMenu() =>
        // 43 command bindings in ToolsMenu.axaml before #491; a shorter list would prove less. Eight left with
        // their features: the five AI fix rows and AI settings (#1106), the highway screenshot (#1111)
        // and the AI song tones (#1152).
        Assert.Equal(35, Before.Select(r => r.Command).Distinct(StringComparer.Ordinal).Count());

    [Fact]
    public void TheOneFhpRow_RunsBothGenerators_ThroughTheScopeItsLabelNames()
    {
        var generate = Group("Menu_GroupGenerate");
        var row = generate.Elements(Ns + "MenuItem").First();
        Assert.Equal("{Binding FhpGeneration.GenerateFhpForScopeCommand}", (string?)row.Attribute("Command"));
        Assert.Equal("{Binding EditingAvailability.GenerateFhpLabel}", (string?)row.Attribute("Header"));

        var maintenance = DispatchProxy.Create<ITestMaintenance, CallLog>();
        var selection = new SelectionService();
        var state = new ProjectState();
        var fhp = new FhpGenerationViewModel(maintenance,
            new EditingAvailability(selection, state, FakeLocalization.KeysOnly()), state, FakeLocalization.KeysOnly());

        fhp.GenerateFhpForScopeCommand.Execute(null);
        selection.SelectedNotes.Add(new GuitarNote());
        fhp.GenerateFhpForScopeCommand.Execute(null);

        Assert.Equal(
            [nameof(ITestMaintenance.GenerateFhp), nameof(ITestMaintenance.GenerateFhpForSelection)],
            ((CallLog)(object)maintenance).Calls);
    }

    /// <summary>Records which members of an interface were called, in order.</summary>
    public class CallLog : DispatchProxy
    {
        public List<string> Calls { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Calls.Add(targetMethod!.Name);
            return targetMethod.ReturnType == typeof(CommandResult) ? CommandResult.Silent : null;
        }
    }

    [Fact]
    public void Tools_ListsItsGroupsInTheOrderAChartIsMade()
    {
        var keys = Tools().Elements(Ns + "MenuItem").Select(Key).ToList();

        // Separate stems moved to File ▸ Audio (#494); the AI chat row went with the chat (#1106).
        Assert.Equal(
            ["Menu_GroupGenerate", "Menu_GroupFixChart", "Menu_GroupRepeats", "Menu_GroupTones",
                "Menu_ShowlightsEditor", "Menu_GroupInspect"], keys);
    }

    [Fact]
    public void NothingUnderTools_IsDeeperThanOneSubmenu()
    {
        var nested = Tools().Elements(Ns + "MenuItem")
            .SelectMany(group => group.Elements(Ns + "MenuItem"))
            .Where(row => row.Elements(Ns + "MenuItem").Any())
            .Select(Key)
            .ToList();

        Assert.True(nested.Count == 0, "a Tools row opens a third level: " + string.Join(", ", nested));
    }

    public static TheoryData<string, string[]> Groups() => new()
    {
        {
            "Menu_GroupGenerate",
            [
                "FhpGeneration.GenerateFhpForScopeCommand", "EditCommands.GenerateHandShapeCommand", "EditCommands.GenerateArpeggioCommand",
                "EditCommands.GenerateHandShapesForArrangementCommand", "EditCommands.AcceptSuggestedHandShapesCommand",
                "EditCommands.AcceptSuggestedArpeggiosCommand", "ChordTools.ApplyHandShapeTemplateToChordsCommand", "EditCommands.GenerateStructureCommand",
                "ShellDialogs.OpenLevelGenerationCommand",
            ]
        },
        {
            "Menu_GroupFixChart",
            [
                "ShellDialogs.FixChartCommand", "EditCommands.ApplyDlcBuilderFixesCommand", "EditCommands.RefretCommand", "EditCommands.RemoveDoubleStopChordNamesCommand", "EditCommands.SquashLevelsCommand",
            ]
        },
        {
            "Menu_GroupRepeats",
            [
                "EditCommands.PropagatePhraseCommand", "ChartEditor.LinkedMeasures.LinkIdenticalCommand",
                "ShellDialogs.OpenLinkGroupsCommand",
            ]
        },
        {
            "Menu_GroupTones",
            [
                "ShellDialogs.OpenToneDesignerCommand", "ToneRig.OpenPedalboardCommand",
                "ShellDialogs.OpenTunerCommand",
            ]
        },
        {
            "Menu_GroupInspect",
            [
                "ShellDialogs.OpenQualityReportCommand", "ShellDialogs.OpenChartDiffCommand",
                "ShellDialogs.OpenBatchLintCommand",
            ]
        },
    };

    [Fact]
    public void NoMenuOrPaletteEntry_OpensTheRemovedAiChat_OrTakesAScreenshot()
    {
        var commands = MenuCommands(MainMenuSource.Document().Root!);
        Assert.DoesNotContain(commands, c => c.Contains("AiChat", StringComparison.Ordinal) || c.Contains("AiChart", StringComparison.Ordinal));
        Assert.DoesNotContain(commands, c => c.Contains("Screenshot", StringComparison.Ordinal));

        var catalog = File.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "DotCharter.UI", "ViewModels", "CommandPalette", "CommandCatalog.cs"));
        foreach (var id in new[] { "\"tools.aiChat\"", "\"view.toggleAiChat\"", "\"tools.aiFix", "\"tools.aiSettings\"", "\"view.screenshot\"" })
            Assert.DoesNotContain(id, catalog, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Groups))]
    public void EachGroup_HoldsItsRowsInOrder(string groupKey, string[] commands) =>
        Assert.Equal(commands, Group(groupKey).Elements(Ns + "MenuItem").Select(Command));

    [Theory]
    [InlineData("Resources.resx")]
    [InlineData("Resources.de-DE.resx")]
    [InlineData("Resources.ja-JP.resx")]
    public void TheRegroupsStrings_AreInEveryLanguage_AndTheFoldedGroupNamesAreGone(string file)
    {
        var data = XDocument.Load(Path.Combine(TestPaths.RepoRoot(), "DotCharter.Localization", file)).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!);

        // The scope row's two labels are named in C#, not in markup, so the menu's own key lint cannot see them.
        foreach (var key in new[] { EditingAvailability.KeyGenerateFhpSelection, EditingAvailability.KeyGenerateFhpArrangement })
            Assert.False(string.IsNullOrWhiteSpace(data.GetValueOrDefault(key)), $"{file} has no text for {key}");
        Assert.NotEqual(data[EditingAvailability.KeyGenerateFhpSelection], data[EditingAvailability.KeyGenerateFhpArrangement]);

        string[] folded =
        [
            "Menu_GroupFhp", "Menu_GroupHandShapes", "Menu_GroupStructureLevels", "Menu_GroupReview",
            "Menu_GroupToneSound", "Menu_GroupTiming",
        ];
        foreach (var gone in folded) Assert.False(data.ContainsKey(gone), $"{file} still carries the folded group name {gone}");
    }

    private static XElement Tools() =>
        XDocument.Load(Path.Combine(MainMenuSource.MenusDirectory, "ToolsMenu.axaml")).Root!;

    private static XElement Group(string key) => Tools().Elements(Ns + "MenuItem").Single(e => Key(e) == key);

    private static string Key(XElement item) =>
        Regex.Match((string?)item.Attribute("Header") ?? "", @"Loc (\w+)").Groups[1].Value;

    private static string Command(XElement item) =>
        Regex.Match((string?)item.Attribute("Command") ?? "", @"\{Binding ([\w.]+)").Groups[1].Value;

    private static HashSet<string> MenuCommands(XElement root) =>
        root.Descendants(Ns + "MenuItem").Select(Command).Where(c => c.Length > 0).ToHashSet(StringComparer.Ordinal);
}
