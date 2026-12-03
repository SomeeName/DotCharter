namespace DotCharter.Tests.UI;

/// <summary>
///     AI work on project tones goes through the MCP server. Nothing in the menus, the command palette
///     or the Tone designer offers the AI song tones (#1152), the estimate from audio or the AI creator (#1143).
/// </summary>
public sealed class RemovedAiToneCommandsTests
{
    private static readonly string[] Removed =
        ["GenerateRocksmithTones", "GenerateTonesFromAudio", "CreateWithAi", "tools.generateRocksmithTones"];

    [Fact]
    public void NoMenu_Palette_OrToneDesigner_OffersThem()
    {
        var menu = MainMenuSource.ReadAllText();
        var palette = Read("DotCharter.UI", "ViewModels", "CommandPalette", "CommandCatalog.cs");
        var designer = Read("DotCharter.UI", "Views", "Dialogs", "ToneDesignerDialogView.axaml");
        var rig = Read("DotCharter.UI", "ViewModels", "Shell", "ToneRigViewModel.cs");

        // The neighbours are still there, so the reads below look at the right files.
        Assert.Contains("ToneRig.OpenPedalboardCommand", menu, StringComparison.Ordinal);
        Assert.Contains("\"tools.pedalboard\"", palette, StringComparison.Ordinal);
        foreach (var removed in Removed)
        {
            foreach (var source in new[] { menu, palette, designer, rig })
                Assert.DoesNotContain(removed, source, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string Read(params string[] path) => UiSourceTree.ReadAllText(Path.Combine([TestPaths.RepoRoot(), .. path]));
}
