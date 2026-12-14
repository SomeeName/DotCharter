namespace DotCharter.Mcp;

/// <summary>
///     Draws the pictures <c>render_measures</c> answers with: the editor's 2D timeline over a stretch of one arrangement, and the
///     Inspector's fingering board for one grip. Both are drawn offscreen into images of their own; nothing is added to a window
///     and the visible editor is not touched. Called on the UI thread only. When a picture cannot be drawn (no graphics device,
///     say) it throws <see cref="InvalidOperationException" /> with the reason.
/// </summary>
public interface IMcpChartImages
{
    /// <summary>
    ///     Gets the drawing ready off the UI thread (the timeline's graphics device), so the drawing calls that follow do
    ///     not make it on the UI thread. Never throws: a device that cannot be made is reported by <see cref="Timeline" />.
    /// </summary>
    Task PrepareAsync() => Task.CompletedTask;

    /// <summary>
    ///     The timeline of <paramref name="level" /> of <paramref name="arrangement" /> from <paramref name="fromMs" /> to
    ///     <paramref name="toMs" />, as a PNG. <paramref name="project" /> is the project the arrangement belongs to when that
    ///     is not the open one (a scratch copy): its beat grid is drawn instead of the editor's.
    /// </summary>
    McpPng Timeline(Arrangement arrangement, ChartLevel level, double fromMs, double toMs, int width, int height, ChartProject? project = null);

    /// <summary>The fingering board for <paramref name="template" /> (its frets and finger numbers), as a PNG.</summary>
    McpPng Grip(Arrangement arrangement, ChordTemplate template);
}

/// <summary>One PNG image and its size in pixels.</summary>
public sealed record McpPng(byte[] Bytes, int Width, int Height);
