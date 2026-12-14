using System.Globalization;
using DotCharter.Tone.Diagnostics;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     An arrangement, a measure range (1-based, inclusive), optionally a level (the one the other read tools default to when
///     left out), a hand shape's start, and whether to send the images inline.
/// </summary>
internal sealed record RenderMeasuresArgs(int Arrangement, string ArrangementName, int FromMeasure, int ToMeasure, string? HandShape = null,
    bool Image = false, int? Level = null);

/// <summary>
///     <c>render_measures</c>: draws a few measures of one arrangement as the charter sees them on the 2D timeline, and
///     optionally the Inspector's fingering board for one hand shape, through <see cref="IMcpChartImages" />, and writes
///     them as PNG files into the project's <c>export/renders/</c> folder (a temp folder the answer names when the project
///     has no file yet), replacing files of the same name. The range and the picture are capped so a render stays well
///     inside the read timeout. Changes no chart data.
/// </summary>
internal sealed class McpRenderTool(IUiDispatcher ui, IMcpOpenChart chart, IMcpChartImages? images)
{
    /// <summary>The most measures one render draws.</summary>
    public const int MaxMeasures = 8;

    /// <summary>How wide one measure is drawn, in pixels.</summary>
    public const int PixelsPerMeasure = 360;

    /// <summary>How tall the timeline picture is, in pixels.</summary>
    public const int TimelineHeight = 420;

    /// <summary>The folder under <c>export/</c> the pictures go into.</summary>
    public const string FolderName = "renders";

    /// <summary>The most PNG bytes sent inline as image content; larger pictures are sent as paths only.</summary>
    public const int MaxInlineBytes = 1024 * 1024;

    public async Task<object> RenderAsync(RenderMeasuresArgs a)
    {
        if (a.ToMeasure - a.FromMeasure + 1 > MaxMeasures)
            throw new McpToolException($"render at most {MaxMeasures} measures at a time");
        // The graphics device is made off the UI thread, so the draw below does not stall the editor.
        if (images is not null) await images.PrepareAsync();
        var job = await ui.InvokeAsync(() => Draw(a));
        Directory.CreateDirectory(job.Folder);
        var files = new List<object>();
        var inline = new List<byte[]>();
        foreach (var (kind, name, png) in job.Pictures)
        {
            var path = Path.Combine(job.Folder, name);
            await File.WriteAllBytesAsync(path, png.Bytes);
            files.Add(new { kind, path, width = png.Width, height = png.Height, bytes = png.Bytes.Length });
            inline.Add(png.Bytes);
        }

        var sendInline = a.Image && inline.Sum(b => (long)b.Length) <= MaxInlineBytes;
        var body = new
        {
            projectId = job.ProjectId,
            arrangement = a.Arrangement,
            level = job.Level,
            fromMeasure = a.FromMeasure,
            toMeasure = a.ToMeasure,
            fromMs = job.FromMs,
            toMs = job.ToMs,
            folder = job.Folder,
            temporaryFolder = job.Temporary,
            images = files,
            inline = sendInline,
            note = a.Image && !sendInline
                ? $"The images are larger than {MaxInlineBytes / 1024} KB together, so only their paths are sent."
                : "Drawn offscreen; the editor's view did not move. Files of the same name are replaced on the next call."
        };
        return sendInline ? new McpImageAnswer(body, inline) : body;
    }

    private Job Draw(RenderMeasuresArgs a)
    {
        var scope = McpChartScope.Open(chart, a.Arrangement, a.ArrangementName, a.Level);
        var (first, last) = scope.Measures(a.FromMeasure, a.ToMeasure);
        if (scope.Grid.MeasureCount == 0) throw new McpToolException("the chart has no beat map, so it has no measures to draw");
        if (images is null) throw new McpToolException("chart pictures are not available in this build");

        ChordTemplate? template = null;
        string? at = null;
        if (a.HandShape is { } text)
        {
            if (!scope.Grid.TryParse(text, out var position))
                throw new McpToolException($"\"{text}\" is not a grid position such as 3.1 or 3.1+1/2");
            var shape = scope.Level.HandShapes.FirstOrDefault(h => h.Position == position)
                        ?? throw new McpToolException($"no hand shape starts at {text}; see get_hand_shapes");
            template = scope.Arrangement.ChordTemplates.FirstOrDefault(t => t.Id == shape.TemplateId)
                       ?? throw new McpToolException($"the hand shape at {text} has no chord template {shape.TemplateId}");
            at = scope.Grid.Spell(position);
        }

        var fromMs = scope.Grid.Ms(new FractionalPosition(scope.Grid.MeasureStartBeat(first)));
        var toMs = scope.Grid.Ms(new FractionalPosition(scope.Grid.MeasureEndBeat(last)));
        if (toMs <= fromMs) throw new McpToolException($"measures {first} to {last} have no length to draw");
        // A scratch's pictures are named apart, so they never replace the live chart's.
        var prefix = chart is McpScratchChart scratch ? scratch.Id + " " : "";
        var stem = string.Create(CultureInfo.InvariantCulture, $"{prefix}arrangement {a.Arrangement} level {scope.LevelIndex} measures {first}-{last}");
        var pictures = new List<(string, string, McpPng)>();
        try
        {
            pictures.Add(("timeline", stem + ".png", images.Timeline(scope.Arrangement, scope.Level, fromMs, toMs, (last - first + 1) * PixelsPerMeasure, TimelineHeight,
                scope.Project)));
            if (template is not null)
                pictures.Add(("fingering", SafeFileName.Make($"{prefix}arrangement {a.Arrangement} grip {at}") + ".png", images.Grip(scope.Arrangement, template)));
        }
        catch (InvalidOperationException e)
        {
            throw new McpToolException($"the picture cannot be drawn: {e.Message}");
        }

        var temporary = string.IsNullOrWhiteSpace(chart.ProjectPath);
        var folder = temporary
            ? Path.Combine(Path.GetTempPath(), "DotCharter renders", SafeFileName.Make(scope.Project.ProjectId))
            : Path.Combine(McpFilePaths.ExportFolder(chart.ProjectPath), FolderName);
        return new Job(scope.Project.ProjectId, scope.LevelIndex, fromMs, toMs, folder, temporary, pictures);
    }

    private sealed record Job(string ProjectId, int Level, double FromMs, double ToMs, string Folder, bool Temporary,
        IReadOnlyList<(string Kind, string Name, McpPng Png)> Pictures);
}

/// <summary>A tool answer that also carries PNG images, sent as MCP image content after the JSON text.</summary>
internal sealed record McpImageAnswer(object Body, IReadOnlyList<byte[]> Pngs);
