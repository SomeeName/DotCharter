using DotCharter.Services.State;

namespace DotCharter.Mcp;

/// <summary>
///     The editor's open chart for the MCP tools: the project <see cref="ProjectState" /> holds and the
///     level the editor shows. An arrangement the editor is not on reports the level the editor would
///     open it on (the hardest one, <see cref="ChartLevels.Hardest" />).
/// </summary>
public sealed class McpOpenChart(ProjectState state) : IMcpOpenChart
{
    private readonly ProjectState _state = state ?? throw new ArgumentNullException(nameof(state));

    public ChartProject? Project => _state.ActiveProject;

    public int ShownLevel(Arrangement arrangement)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        var level = ReferenceEquals(arrangement, _state.ActiveArrangement) ? _state.ActiveLevel : null;
        level ??= ChartLevels.Hardest(arrangement);
        var index = level is null ? -1 : arrangement.Levels.IndexOf(level);
        return Math.Max(0, index);
    }
}
