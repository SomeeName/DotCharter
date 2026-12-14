using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DotCharter.Tests.UI;

/// <summary>
///     The #494 small moves only MOVE commands: each one is still a menu row, still in the palette under the
///     same id, and the file, tools, tempo, help and edit menus have the shapes the issue names.
/// </summary>
public sealed class SmallMovesReachabilityTests
{
    private static readonly XNamespace Ns = "https://github.com/avaloniaui";

    private static XElement Menu(string file) =>
        XDocument.Load(Path.Combine(MainMenuSource.MenusDirectory, file)).Root!;

    private static string Key(XElement item) =>
        Regex.Match((string?)item.Attribute("Header") ?? "", @"Loc (\w+)").Groups[1].Value;

    private static string Command(XElement item) =>
        Regex.Match((string?)item.Attribute("Command") ?? "", @"\{Binding ([\w.]+)\}").Groups[1].Value;

    private static IEnumerable<XElement> Rows(XElement menu) => menu.Elements(Ns + "MenuItem");

    private static XElement Group(XElement menu, string key) => Rows(menu).Single(e => Key(e) == key);

    private static string Catalog() => File.ReadAllText(Path.Combine(
        TestPaths.RepoRoot(), "DotCharter.UI", "ViewModels", "CommandPalette", "CommandCatalog.cs"));

    private static void AssertPaletteRow(string id, string commandTail) =>
        Assert.Matches($@"""{Regex.Escape(id)}"",[^;]*\b{Regex.Escape(commandTail)}\b", Catalog());

    [Fact]
    public void FileAudio_holds_attach_youtube_and_separate_stems_and_they_left_their_old_places()
    {
        var file = Menu("FileMenu.axaml");
        var audio = Group(file, "Menu_GroupAudio");

        Assert.Equal(["Project.AttachAudioCommand", "Imports.AttachYoutubeAudioCommand", "StemSeparation.SeparateStemsCommand"],
            Rows(audio).Select(Command));
        Assert.DoesNotContain(Rows(file), r => Key(r) == "Menu_AttachAudio");
        Assert.DoesNotContain(Group(file, "Menu_Import").Descendants(Ns + "MenuItem"),
            r => Command(r) == "Imports.AttachYoutubeAudioCommand");
        Assert.DoesNotContain(Menu("ToolsMenu.axaml").Descendants(Ns + "MenuItem"),
            r => Command(r) == "StemSeparation.SeparateStemsCommand");
        AssertPaletteRow("tools.separateStems", "SeparateStemsCommand");
        AssertPaletteRow("file.attachYoutubeAudio", "AttachYoutubeAudioCommand");
    }

    [Fact]
    public void Tools_Tones_still_holds_three_rows_after_separate_stems_left()
    {
        var tones = Group(Menu("ToolsMenu.axaml"), "Menu_GroupTones");

        Assert.True(Rows(tones).Count() >= 3, "a submenu under three rows fails MainMenuLocalizationTests");
    }

    [Fact]
    public void TempoMap_has_one_Start_and_end_row_and_the_five_palette_ids_still_open_it()
    {
        var rows = Rows(Menu("TempoMapMenu.axaml")).ToList();

        Assert.Equal("ShellDialogs.OpenStartEndDialogCommand", Command(rows.Single(r => Key(r) == "Menu_StartEnd")));
        Assert.DoesNotContain(rows, r => Key(r) == "Menu_GroupStartEnd");
        AssertPaletteRow("tempo.startEnd", "OpenStartEndDialogCommand");
        AssertPaletteRow("tempo.setDefaultStartSilence", "OpenSetDefaultStartSilenceDialogCommand");
        AssertPaletteRow("tempo.addSilenceAtStart", "OpenAddSilenceAtStartDialogCommand");
        AssertPaletteRow("tempo.addSilenceAtEnd", "OpenAddSilenceAtEndDialogCommand");
        AssertPaletteRow("tempo.addMeasuresAtStart", "OpenAddMeasuresAtStartDialogCommand");
        AssertPaletteRow("tempo.addMeasuresAtEnd", "OpenAddMeasuresAtEndDialogCommand");
    }

    /// <summary>Insert measures at playhead is a playhead verb, so it sits with Insert / Remove beat,
    /// not inside Start &amp; end, and has its own palette id.</summary>
    [Fact]
    public void TempoMap_has_an_Insert_measures_at_playhead_row_and_palette_id()
    {
        var rows = Rows(Menu("TempoMapMenu.axaml")).ToList();

        Assert.Equal("ShellDialogs.OpenInsertMeasuresAtPlayheadDialogCommand",
            Command(rows.Single(r => Key(r) == "Menu_InsertMeasuresAtPlayhead")));
        AssertPaletteRow("tempo.insertMeasures", "OpenInsertMeasuresAtPlayheadDialogCommand");
    }

    [Fact]
    public void Help_opens_on_shortcuts_about_and_updates_with_the_diagnostics_below_a_separator()
    {
        var help = Menu("HelpMenu.axaml");
        var items = help.Elements().Where(e => e.Name.LocalName is "MenuItem" or "Separator")
            .Select(e => e.Name.LocalName == "Separator" ? "-" : Key(e)).ToList();

        Assert.Equal(
            ["Menu_KeyboardShortcuts", "-", "Menu_About", "Menu_License", "-", "Menu_CheckForUpdates", "-",
                "Menu_UsageStatistics", "Menu_SessionHealth"], items);
        AssertPaletteRow("help.usageStatistics", "ShowUsageStatisticsCommand");
        AssertPaletteRow("help.sessionHealth", "ShowDiagnosticsCommand");
    }

    [Fact]
    public void EditBookmarks_is_one_row_that_opens_the_dialog_and_the_digit_toggles_stay_in_the_palette()
    {
        var edit = Menu("EditMenu.axaml");
        var row = edit.Descendants(Ns + "MenuItem").Single(e => Key(e) == "Menu_Bookmarks");

        Assert.Equal("ShellDialogs.OpenBookmarksCommand", Command(row));
        Assert.Empty(row.Elements(Ns + "MenuItem"));
        AssertPaletteRow("edit.bookmarks", "OpenBookmarksCommand");
        Assert.Contains("edit.toggleBookmark.", Catalog());
        Assert.Contains("BookmarkBase", File.ReadAllText(Path.Combine(
            TestPaths.RepoRoot(), "DotCharter.UI", "Input", "AppKeybindRegistrar.cs")));
    }

    /// <summary>#1104: song details are edited in File ▸ Song metadata…, not on the Song tab.</summary>
    [Fact]
    public void Song_details_are_edited_from_the_File_menu_and_not_on_the_Song_tab()
    {
        var view = File.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "DotCharter.UI", "Views", "Editor", "Inspector",
            "SongInspectorView.axaml"));

        Assert.DoesNotContain("SongInfoCard", view);
        Assert.DoesNotContain("OpenSongMetadataCommand", view);
        Assert.Equal("ShellDialogs.OpenSongMetadataCommand",
            Command(Rows(Menu("FileMenu.axaml")).Single(r => Key(r) == "Menu_SongMetadata")));
    }

    /// <summary>
    ///     #1111: the highway screenshot command is gone from every place that offered it: File ▸ Export, the
    ///     toolbar's Export pop-up, the 3D preview strip and the strings. <c>Preview3DView</c> is never built
    ///     headless, so the markup is what is checked.
    /// </summary>
    [Fact]
    public void The_highway_screenshot_command_is_gone_everywhere()
    {
        var ui = Path.Combine(TestPaths.RepoRoot(), "DotCharter.UI");
        foreach (var file in new[]
                 {
                     Path.Combine(ui, "Views", "Shell", "Menus", "FileMenu.axaml"),
                     Path.Combine(ui, "Views", "Shell", "Menus", "ToolsMenu.axaml"),
                     Path.Combine(ui, "Views", "Shell", "Popovers", "ExportPopoverView.axaml"),
                     Path.Combine(ui, "Views", "Editor", "Preview3DView.axaml"),
                     Path.Combine(ui, "ViewModels", "CommandPalette", "CommandCatalog.cs"),
                     Path.Combine(ui, "Input", "AppKeybindRegistrar.cs"),
                 })
        {
            Assert.DoesNotContain("Screenshot", File.ReadAllText(file), StringComparison.Ordinal);
        }

        var strings = File.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "DotCharter.Localization", "Resources.resx"));
        Assert.DoesNotContain("name=\"Menu_Screenshot", strings, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"Preview3D_Screenshot_Tip\"", strings, StringComparison.Ordinal);
    }
}
