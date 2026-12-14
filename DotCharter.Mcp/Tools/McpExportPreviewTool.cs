using System.Globalization;
using DotCharter.Services.Export.Preview;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     <c>get_export_preview</c>: what a Rocksmith export would drop, change or refuse in the open project, from a dry
///     run of the export's own steps on a copy (<see cref="RocksmithExportPreview" />), the list the export dialog shows.
///     Nothing is written.
/// </summary>
internal static class McpExportPreviewTool
{
    /// <summary>The most changes one answer lists; the count is always whole.</summary>
    public const int MaxChanges = 500;

    public static async Task<object> ReadAsync(IUiDispatcher ui, IMcpOpenChart chart, Func<AppConfig>? config)
    {
        var (copy, songLengthMs) = await ui.InvokeAsync(() =>
            (ChartProjectCloner.Clone(McpChartScope.RequireProject(chart), retainIdentities: true), chart.AudioLengthMs));
        var settings = config?.Invoke() ?? new AppConfig();
        var changes = await Task.Run(() => RocksmithExportPreview.Build(copy,
            RocksmithExportPreview.OptionsFor(settings, Math.Max(0, songLengthMs), settings.ExportFixLowBassTuning)));
        return new Dictionary<string, object?>
        {
            ["count"] = changes.Count,
            ["truncated"] = changes.Count > MaxChanges,
            ["changes"] = changes.Take(MaxChanges).Select(Row).ToList()
        };
    }

    private static Dictionary<string, object?> Row(ExportChange c)
    {
        var row = new Dictionary<string, object?> { ["kind"] = Kind(c.Kind), ["arrangement"] = c.Arrangement };
        if (c.TimeMs is { } ms) row["ms"] = ms;
        if (c.Measure is { } measure) row["measure"] = measure;
        if (c.String is { } s) row["string"] = s;
        if (c.Fret is { } fret) row["fret"] = fret;
        if (c.Subject.Length > 0) row["subject"] = c.Subject;
        if (c.Before.Length > 0) row["before"] = c.Before;
        if (c.After.Length > 0) row["after"] = c.After;
        return row;
    }

    private static string Kind(ExportChangeKind kind)
    {
        var name = kind.ToString();
        return char.ToLower(name[0], CultureInfo.InvariantCulture) + name[1..];
    }
}
