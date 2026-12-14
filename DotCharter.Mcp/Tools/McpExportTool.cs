using DotCharter.Services.Export;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     <c>export_rocksmith</c>: builds the open project's Rocksmith package with the build the export dialog runs and
///     writes it to the project's own <c>export/</c> folder, nothing elsewhere. It is not a chart edit, so it is not a
///     proposal and cannot be undone; the app never overwrites a package the charter edited.
/// </summary>
internal sealed class McpExportTool(IUiDispatcher ui, IMcpOpenChart chart, IRocksmithProjectExporter? exporter)
{
    public async Task<object> ExportAsync()
    {
        var (path, copy, audioLengthMs) = await ui.InvokeAsync(() =>
        {
            var project = McpChartScope.RequireProject(chart);
            return (chart.ProjectPath, ChartProjectCloner.Clone(project, retainIdentities: true), chart.AudioLengthMs);
        });
        if (exporter is null) throw new McpToolException("this app cannot export from here");
        if (string.IsNullOrWhiteSpace(path))
            throw new McpToolException("the project has no file yet, so it has no export folder; the charter saves it first");
        var result = await Task.Run(() => exporter.ExportAsync(path, copy, audioLengthMs, CancellationToken.None));
        return result.Path is null
            ? throw new McpToolException($"nothing was exported: {result.Refusal}")
            : new { status = "exported", path = result.Path, warnings = result.Warnings };
    }
}
