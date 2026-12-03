namespace DotCharter.Mcp;

/// <summary>
///     The chart open in the editor, as the MCP tools see it. Read on the UI thread only: the
///     server hops there once per tool call (<c>IUiDispatcher.InvokeAsync</c>).
/// </summary>
public interface IMcpOpenChart
{
    /// <summary>The open project, or null when no chart is open.</summary>
    ChartProject? Project { get; }

    /// <summary>The level index the editor shows for an arrangement of <see cref="Project" />.</summary>
    int ShownLevel(Arrangement arrangement);
}
