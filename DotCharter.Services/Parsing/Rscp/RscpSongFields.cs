using System.Xml.Linq;

namespace DotCharter.Services.Parsing.Rscp;

/// <summary>The song-level <c>dc*</c> header fields the project file writes after the metadata: volumes and the export dialog's choices.</summary>
internal static class RscpSongFields
{
    public static void Add(XElement root, ChartData chart)
    {
        AddVolumes(root, chart);
        AddExportFields(root, chart);
    }

    /// <summary>The song's own export volumes, the signatures they were measured from and the manual flags; absent while unmeasured.</summary>
    private static void AddVolumes(XElement root, ChartData chart)
    {
        if (chart.AudioVolume is { } audioVolume) root.Add(new XElement("dcAudioVolume", RscpWriter.FormatDouble(audioVolume)));
        if (chart.PreviewVolume is { } previewVolume) root.Add(new XElement("dcPreviewVolume", RscpWriter.FormatDouble(previewVolume)));
        if (!string.IsNullOrWhiteSpace(chart.AudioVolumeSignature)) root.Add(new XElement("dcAudioVolumeSig", chart.AudioVolumeSignature.Trim()));
        if (!string.IsNullOrWhiteSpace(chart.PreviewVolumeSignature)) root.Add(new XElement("dcPreviewVolumeSig", chart.PreviewVolumeSignature.Trim()));
        if (chart.AudioVolumeManual) root.Add(new XElement("dcAudioVolumeManual", "true"));
        if (chart.PreviewVolumeManual) root.Add(new XElement("dcPreviewVolumeManual", "true"));
        if (chart.PreviewStartMs is { } previewStart and >= 0) root.Add(new XElement("dcPreviewStartMs", RscpWriter.FormatDouble(previewStart)));
    }

    /// <summary>What the export dialog remembers for this song; absent while unset.</summary>
    private static void AddExportFields(XElement root, ChartData chart)
    {
        if (!string.IsNullOrWhiteSpace(chart.ExportPreviewAudioPath)) root.Add(new XElement("dcExportPreviewAudio", chart.ExportPreviewAudioPath.Trim()));
        if (!string.IsNullOrWhiteSpace(chart.ExportAlbumArtPath)) root.Add(new XElement("dcExportAlbumArt", chart.ExportAlbumArtPath.Trim()));
        if (!string.IsNullOrWhiteSpace(chart.ExportOutputPath)) root.Add(new XElement("dcExportOutput", chart.ExportOutputPath.Trim()));
        if (chart.ExportTestFolder is { } testFolder) root.Add(new XElement("dcExportTestFolder", testFolder.Trim()));
    }
}
