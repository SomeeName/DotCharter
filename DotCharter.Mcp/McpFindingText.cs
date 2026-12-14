using DotCharter.Services.Editing.Quality;

namespace DotCharter.Mcp;

/// <summary>
///     The words of a cleared finding as an AI client reads them: always English, like get_findings.
///     The app hands this to <c>ChartProposalHost</c> when it builds the host.
/// </summary>
public static class McpFindingText
{
    private static readonly McpEnglishText Text = new();

    /// <summary>The English message of a finding.</summary>
    public static string English(QualityFinding finding) => QualityFindingText.Message(finding, Text);
}
