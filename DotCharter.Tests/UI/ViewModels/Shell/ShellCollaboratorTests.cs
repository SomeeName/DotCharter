using DotCharter.Presentation.Contracts.Shell;
using DotCharter.Presentation.Shared;
using DotCharter.UI.ViewModels.Shell;

namespace DotCharter.Tests.UI.ViewModels.Shell;

/// <summary>The shell's panel layout and chrome, driven without building the shell (#1765).</summary>
public sealed class ShellCollaboratorTests
{
    private static EditorPanelLayout Layout(AppConfig config, List<bool>? presentations = null, bool editor = true) =>
        new(new EditorPanelInputs(() => config, () => { }, () => editor, () => false),
            value => presentations?.Add(value), _ => { }, () => { });

    [Fact]
    public void ARunHidesThePanesAndItsEndPutsThemBack()
    {
        var calls = new List<bool>();
        var layout = Layout(new AppConfig(), calls);
        layout.IsSheetMusicVisible = true;

        layout.IsGameplayPresentation = true;
        Assert.False(layout.IsInspectorVisible);
        Assert.False(layout.IsSheetMusicVisible);
        Assert.False(layout.IsMinimapShown);

        layout.IsGameplayPresentation = false;
        Assert.True(layout.IsInspectorVisible);
        Assert.True(layout.IsSheetMusicVisible);
        Assert.Equal([true, false], calls);
    }

    [Fact]
    public void ClosingTheInspectorDropsItsTabFlags()
    {
        var layout = Layout(new AppConfig());
        layout.IsStemMixerVisible = true;

        layout.IsInspectorVisible = false;

        Assert.False(layout.IsStemMixerVisible);
    }

    [Fact]
    public void TheMinimapStartsFromTheSavedPreference() =>
        Assert.False(Layout(new AppConfig { ShowMinimap = false }).IsMinimapVisible);

    [Fact]
    public void BackReturnsToTheLastSurfaceThatIsNotShared()
    {
        var surface = ShellDestination.Play;
        var went = new List<ShellDestination>();
        var chrome = new ShellChromeState(() => surface, () => false, went.Add);
        chrome.TrackSurface();
        surface = ShellDestination.Library;
        chrome.TrackSurface();

        chrome.GoBackCommand.Execute(null);

        Assert.Equal([ShellDestination.Play], went);
        Assert.Equal(ShellContext.Playing, chrome.ShellContext);
        Assert.True(chrome.IsBackBarVisible);
    }

    [Fact]
    public void TheWindowTitleCarriesTheDirtyMark() =>
        Assert.Equal("Song* — DotCharter", WindowTitleComposer.Compose("Song", dirty: true));
}
