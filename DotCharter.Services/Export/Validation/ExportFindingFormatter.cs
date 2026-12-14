using DotCharter.Localization;

namespace DotCharter.Services.Export.Validation;

/// <summary>
///     Turns an <see cref="ExportValidationFinding" /> (a localization key and a raw detail
///     payload) into display strings, for the export dialog and the Inspector's issues tab alike.
/// </summary>
public static class ExportFindingFormatter
{
    /// <summary>Every Export.Validation.* resource has one {0} fed by the detail, or no placeholder at all;
    /// a detail written "a|b|c" fills {0}, {1}, {2} (the six-string drop's counts, the duplicate key and the folders holding it).</summary>
    public static string FormatMessage(ExportValidationFinding finding, ILocalizationService localization) =>
        finding.MessageKey is ChartExportValidator.KeySixStringDrop or ChartExportValidator.KeyProjectKeyClash
            ? localization.Format(finding.MessageKey, [.. finding.Detail.Split('|')])
            : localization.Format(finding.MessageKey, finding.Detail);

    /// <summary>The findings whose repair is typing in Song metadata: the glyph warning and the title-case and missing-field notes.</summary>
    public static bool OpensSongMetadata(string messageKey) =>
        messageKey is ChartExportValidator.KeyDisplayNameGlyphs or ChartExportValidator.KeyMetadataTitleCase
            or ChartExportValidator.KeyMetadataMissingTitle or ChartExportValidator.KeyMetadataMissingArtist
            or ChartExportValidator.KeyMetadataMissingAlbum or ChartExportValidator.KeyMetadataMissingAlbumYear;

    /// <summary>"Rhythm · 1:23.456", the arrangement or the time alone, or empty.</summary>
    public static string FormatLocation(ExportValidationFinding finding)
    {
        var time = finding.TimeMs.HasValue
            ? ElapsedTimeLabel.Format(finding.TimeMs.Value, 3)
            : null;

        if (finding.ArrangementName.Length > 0 && time != null) return $"{finding.ArrangementName} · {time}";
        if (finding.ArrangementName.Length > 0) return finding.ArrangementName;
        return time ?? "";
    }
}
