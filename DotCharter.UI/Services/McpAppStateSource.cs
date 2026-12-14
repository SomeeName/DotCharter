using DotCharter.Mcp;
using DotCharter.Tone.Diagnostics;
using DotCharter.UI.ViewModels.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.UI.Services;

/// <summary>
///     What the MCP <c>ping</c> tool reports the app doing: a dialog open comes first, because the charter has to
///     close it before anything can be applied; then a status-bar task, which is how a long command or a save shows itself.
/// </summary>
internal static class McpAppStateSource
{
    /// <summary>The open chart the MCP server reads: the project, this app state and the editor's selection.</summary>
    public static McpOpenChart OpenChart(IServiceProvider services) =>
        new(services.GetRequiredService<DotCharter.Services.State.ProjectState>(), For(services),
            services.GetRequiredService<DotCharter.Services.Editing.Selection.ISelectionService>());

    /// <summary>Reads the state on each call; the services are looked up then, so none is built early. Call on the UI thread.</summary>
    public static Func<McpAppState> For(IServiceProvider services) => () =>
        services.GetService<IAppDialogService>()?.HasOpenDialog == true ? McpAppState.Dialog
        : services.GetService<IStatusBarService>()?.ActiveTasks.Count > 0 ? McpAppState.Busy
        : McpAppState.Idle;
}
