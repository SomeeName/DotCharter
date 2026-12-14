using DotCharter.Services.Editing.Selection;
using DotCharter.Services.State;

namespace DotCharter.Mcp;

/// <summary>
///     The editor's open chart for the MCP tools: the project <see cref="ProjectState" /> holds and the
///     level the editor shows. An arrangement the editor is not on reports the level the editor would
///     open it on (the hardest one, <see cref="ChartLevels.Hardest" />). The selection is the editor's app-wide one.
/// </summary>
public sealed class McpOpenChart(ProjectState state, Func<McpAppState>? appState = null, ISelectionService? selection = null) : IMcpOpenChart
{
    private readonly ProjectState _state = state ?? throw new ArgumentNullException(nameof(state));

    /// <summary>What the app is doing, from the app's dialogs and status-bar tasks; idle when the app gave no source.</summary>
    public McpAppState State => appState?.Invoke() ?? McpAppState.Idle;

    public ChartProject? Project => _state.ActiveProject;

    public string ProjectPath => _state.CurrentProjectPath ?? "";

    public double AudioLengthMs => _state.TotalAudioLengthMs;

    public string AudioFile => _state.CurrentAudioFileName ?? "";

    public Arrangement? ShownArrangement => _state.ActiveArrangement;

    public ISelectionService? Selection => selection;

    public int ShownLevel(Arrangement arrangement)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        var level = ReferenceEquals(arrangement, _state.ActiveArrangement) ? _state.ActiveLevel : null;
        level ??= ChartLevels.Hardest(arrangement);
        var index = level is null ? -1 : arrangement.Levels.IndexOf(level);
        return Math.Max(0, index);
    }
}
