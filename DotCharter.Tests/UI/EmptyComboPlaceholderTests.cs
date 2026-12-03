namespace DotCharter.Tests.UI;

/// <summary>
///     A ComboBox whose value can be LEGITIMATELY empty must say so
///     (2026-08-11): with no <c>PlaceholderText</c> an empty key or vocal-track
///     combo renders as a blank box and reads as broken. Site-anchored on
///     purpose: these are the combos the live audit found blank. Play Mode's
///     own device combos went with its old settings panes (#1095); its window
///     now draws Settings ▸ Audio.
/// </summary>
public sealed class EmptyComboPlaceholderTests
{
    [Fact]
    public void TheKeyCombo_AndTheVocalTrackCombo_SayWhenTheyAreEmpty()
    {
        var song = UiSourceTree.ReadAllText(UiSourceTree.Resolve(Path.Combine(TestPaths.RepoRoot(),
            "DotCharter.UI", "Views", "Editor", "Inspector", "SongInspectorView.axaml")));
        Assert.Contains("PlaceholderText=\"{localization:Loc Combo_NotSet}\"", song, StringComparison.Ordinal);

        var tracks = UiSourceTree.ReadAllText(UiSourceTree.Resolve(Path.Combine(TestPaths.RepoRoot(),
            "DotCharter.UI", "Views", "Shell", "Popovers", "TracksPopoverView.axaml")));
        Assert.Contains("PlaceholderText=\"{localization:Loc Toolbar_Vocals_NoTrack}\"", tracks,
            StringComparison.Ordinal);
    }

    /// <summary>Both resx carry every placeholder key — a key in one language
    /// renders raw in the other.</summary>
    [Theory]
    [InlineData("Combo_SystemDefault")]
    [InlineData("Combo_SelectDevice")]
    [InlineData("Combo_NotSet")]
    [InlineData("Toolbar_Vocals_NoTrack")]
    public void EveryPlaceholderKey_ExistsInBothLanguages(string key)
    {
        foreach (var file in new[] { "Resources.resx", "Resources.de-DE.resx" })
        {
            Assert.Contains($"<data name=\"{key}\"",
                UiSourceTree.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "DotCharter.Localization", file)),
                StringComparison.Ordinal);
        }
    }
}
