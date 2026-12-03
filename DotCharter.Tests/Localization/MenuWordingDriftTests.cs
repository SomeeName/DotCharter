using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DotCharter.Tests.Localization;

/// <summary>
///     One name per thing across the menus, the toolbar popovers and their dialogs (#1098): History reads
///     the same everywhere, both ways to attach audio sit in one group, the toolbar's practice popover does
///     not reuse the Tools menu's name, the two AI tone doors say how they differ, and labels are in
///     sentence case.
/// </summary>
public sealed class MenuWordingDriftTests
{
    private static readonly XNamespace Ns = "https://github.com/avaloniaui";
    private static readonly string[] ResxFiles = ["Resources.resx", "Resources.de-DE.resx", "Resources.ja-JP.resx"];

    public static TheoryData<string> Languages() => [.. ResxFiles];

    [Theory]
    [InlineData("Menus", "EditMenu.axaml")]
    [InlineData("Popovers", "UndoPopoverView.axaml")]
    [InlineData("Popovers", "RedoPopoverView.axaml")]
    public void TheHistoryDoor_UsesTheOneHistoryLabel(string folder, string file)
    {
        var xaml = File.ReadAllText(UiSourceTree.Resolve(Path.Combine(
            TestPaths.RepoRoot(), "DotCharter.UI", "Views", "Shell", folder, file)));
        Assert.Matches(@"Loc History_Menu\}""[^>]*OpenHistoryCommand", xaml);
        Assert.DoesNotContain("Toolbar_History_Full", xaml, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void TheOldFullHistoryString_IsGone_AndThePracticePopoverHasItsOwnName(string file)
    {
        var data = Load(file);
        Assert.False(data.ContainsKey("Toolbar_History_Full"), $"{file} still carries Toolbar_History_Full");
        Assert.DoesNotContain(data["Menu_Tools"], data["Toolbar_ToolsFlyout"], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(data["Menu_Tools"], data["Keybind_OpenToolsPopover"], StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(data.GetValueOrDefault("Menu_GroupInspect")), $"{file} has no Menu_GroupInspect");
    }

    [Theory]
    [InlineData("Menu_GroupTones", "Tone & audio")]
    [InlineData("Toolbar_ToolsFlyout", "Practice setup")]
    [InlineData("Dialog_ArtistSort", "Artist name sort")]
    [InlineData("Dialog_TitleSort", "Title sort")]
    [InlineData("Dialog_AlbumSort", "Album name sort")]
    [InlineData("Picker_SelectRsXmlFile", "Select Rocksmith XML file (.xml)")]
    [InlineData("Picker_SelectEofFile", "Select Editor on Fire file (.eof)")]
    [InlineData("Picker_SelectGpFile", "Select Guitar Pro file (.gp, .gpx, .gp7, .gpa, .gp5, .gp4, .gp3)")]
    [InlineData("Picker_SelectLrcFile", "Select LRC lyric file (.lrc)")]
    [InlineData("Picker_SelectUltraStarFile", "Select UltraStar song file (.txt)")]
    [InlineData("Picker_SelectExportAudio", "Select audio ({0})")]
    public void TheEnglishLabel_ReadsInSentenceCase(string key, string expected) =>
        Assert.Equal(expected, Load("Resources.resx")[key]);

    [Fact]
    public void BothAttachAudioRows_SitTogetherInFileAudio_AndNowhereElse()
    {
        var bar = MainMenuSource.Document();
        var audio = bar.Descendants(Ns + "MenuItem").Single(e => Key(e) == "Menu_GroupAudio");
        var rows = audio.Elements(Ns + "MenuItem").Select(Command).ToList();
        Assert.Single(audio.Ancestors(Ns + "MenuItem"), e => Key(e) == "Menu_File");

        var attach = rows.IndexOf("Project.AttachAudioCommand");
        var youtube = rows.IndexOf("Imports.AttachYoutubeAudioCommand");
        Assert.True(attach >= 0 && youtube == attach + 1, $"File ▸ Audio rows: {string.Join(", ", rows)}");

        foreach (var command in new[] { "Project.AttachAudioCommand", "Imports.AttachYoutubeAudioCommand" })
            Assert.Single(bar.Descendants(Ns + "MenuItem"), e => Command(e) == command);
    }

    private static Dictionary<string, string> Load(string file) =>
        XDocument.Load(Path.Combine(TestPaths.RepoRoot(), "DotCharter.Localization", file)).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!);

    private static string Key(XElement item) =>
        Regex.Match((string?)item.Attribute("Header") ?? "", @"Loc (\w+)").Groups[1].Value;

    private static string Command(XElement item) =>
        Regex.Match((string?)item.Attribute("Command") ?? "", @"\{Binding ([\w.]+)").Groups[1].Value;
}
