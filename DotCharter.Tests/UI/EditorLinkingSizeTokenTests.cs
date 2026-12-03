using System.Text.RegularExpressions;

namespace DotCharter.Tests.UI;

/// <summary>
///     The editor's link surfaces and the timeline lane menu take every size,
///     gap and font size from a token (#1097). They used to spell them as
///     literals, which is how a 13 here and an 11 there drift away from the
///     Fire ladders without anyone noticing in review.
///     <para>
///         A value that is off the spacing ladder may stay as a named local
///         resource in the view (with a comment saying why), and the list of
///         those is pinned below so it can only shrink. Zero is allowed: it
///         resets a size rather than choosing one. Opacity is not a size.
///     </para>
///     <para>
///         Proven non-vacuous by putting <c>Padding="8,4"</c> back on the link
///         banner: the case fails naming the file and the attribute.
///     </para>
/// </summary>
public sealed class EditorLinkingSizeTokenTests
{
    private static readonly string[] Views =
    [
        "DotCharter.UI/Views/Editor/Linking/LinkBannerView.axaml",
        "DotCharter.UI/Views/Editor/Linking/LinkOverlayView.axaml",
        "DotCharter.UI/Views/Editor/Linking/LinkPanelView.axaml",
        "DotCharter.UI/Views/Editor/TimelineLaneMenuView.axaml",
    ];

    private const string SizeProperties =
        "FontSize|Width|Height|MinWidth|MinHeight|MaxWidth|MaxHeight|Padding|Margin|Spacing|ColumnSpacing"
        + "|RowSpacing|ItemSpacing|LineSpacing|BorderThickness|StrokeThickness|CornerRadius";

    private static readonly Regex LiteralAttribute = new(
        $@"(?<![\w.])(?<what>{SizeProperties})=""(?<value>-?[0-9][^""]*)""", RegexOptions.Compiled);

    private static readonly Regex LiteralSetter = new(
        $@"Property=""(?<what>{SizeProperties})""\s+Value=""(?<value>-?[0-9][^""]*)""", RegexOptions.Compiled);

    private static readonly Regex PixelGridTrack = new(
        @"(?<what>ColumnDefinitions|RowDefinitions)=""(?<value>[^""]*[0-9][^""]*)""", RegexOptions.Compiled);

    private static readonly Regex LocalNumericResource = new(
        @"<(?:x:Double|Thickness|GridLength|CornerRadius)\s+x:Key=""(?<key>\w+)""", RegexOptions.Compiled);

    /// <summary>The off-ladder values these views keep as local resources. Shrink-only.</summary>
    private static readonly string[] KnownLocalResources =
    [
        "LinkOverlayView.axaml:LinkHoverLineGap",
        "LinkOverlayView.axaml:LinkHoverTitleGap",
        "LinkOverlayView.axaml:LinkToastActionPadding",
        "LinkPanelView.axaml:LinkPanelActionPadding",
        "LinkPanelView.axaml:LinkSuggestionIndent",
        "TimelineLaneMenuView.axaml:LaneCheckStroke",
        "TimelineLaneMenuView.axaml:LaneRuleHeight",
        "TimelineLaneMenuView.axaml:LaneRuleMargin",
    ];

    [Fact]
    public void TheLinkSurfacesAndLaneMenu_SetNoLiteralSize()
    {
        var offenders = new List<string>();
        foreach (var rel in Views)
        {
            var text = Read(rel);
            var name = Path.GetFileName(rel);
            foreach (var regex in new[] { LiteralAttribute, LiteralSetter, PixelGridTrack })
            {
                foreach (Match m in regex.Matches(text))
                {
                    if (m.Groups["value"].Value == "0") continue;
                    offenders.Add($"{name}: {m.Groups["what"].Value}=\"{m.Groups["value"].Value}\"");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "use a FireSize*/FireSpace*/FirePad* token of the SAME value (Styles/FireTokens/Ladders.axaml), "
            + $"or a named local resource with a comment if the value is off the ladder:{Environment.NewLine}  "
            + string.Join(Environment.NewLine + "  ", offenders));
    }

    [Fact]
    public void TheLocalOffLadderResources_OnlyShrink()
    {
        var found = Views
            .SelectMany(rel => LocalNumericResource.Matches(Read(rel))
                .Select(m => $"{Path.GetFileName(rel)}:{m.Groups["key"].Value}"))
            .ToList();

        var added = found.Except(KnownLocalResources).ToList();
        Assert.True(added.Count == 0,
            "a new local size resource: put an on-ladder value in Ladders.axaml as a token instead, "
            + $"or add it here with the reason in the view:{Environment.NewLine}  " + string.Join(", ", added));
        Assert.True(found.Count == KnownLocalResources.Length,
            "a local resource is gone: remove it from KnownLocalResources so the list stays exact: "
            + string.Join(", ", KnownLocalResources.Except(found)));
    }

    private static string Read(string rel) =>
        SourceText.StripMarkupComments(File.ReadAllText(Path.Combine(TestPaths.RepoRoot(), rel)));
}
