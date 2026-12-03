using DotCharter.Localization;
using DotCharter.Services.Export.Validation;

namespace DotCharter.Services.Editing.Quality;

/// <summary>
/// A finding's message in its own check's words: the rule's text or the export gate's
///     resx message.
/// </summary>
public static class QualityFindingText
{
    public static string Message(QualityFinding finding, ILocalizationService localization)
    {
        if (finding.Rule != null) return ArrangementIssueText.Of(finding.Rule, localization);
        return finding.Export != null ? ExportFindingFormatter.FormatMessage(finding.Export, localization) : finding.Code;
    }
}
