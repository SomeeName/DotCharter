using DotCharter.Services.Editing.Selection;

namespace DotCharter.Mcp;

/// <summary>
///     The chart open in the editor, as the MCP tools see it. Read on the UI thread only: the
///     server hops there once per tool call (<c>IUiDispatcher.InvokeAsync</c>).
/// </summary>
public interface IMcpOpenChart
{
    /// <summary>The open project, or null when no chart is open.</summary>
    ChartProject? Project { get; }

    /// <summary>Where the open project is saved (its <c>.dcproj</c>), or empty while it has no file yet.</summary>
    string ProjectPath { get; }

    /// <summary>The length of the song's audio in milliseconds, 0 when none is loaded.</summary>
    double AudioLengthMs { get; }

    /// <summary>The level index the editor shows for an arrangement of <see cref="Project" />.</summary>
    int ShownLevel(Arrangement arrangement);

    /// <summary>The song audio as the session declares it (a name relative to the project folder, or a full path); empty for none.</summary>
    string AudioFile => "";

    /// <summary>What the app is doing, for <c>ping</c>: idle, running a long command or save, or showing a dialog. Read on the UI thread.</summary>
    McpAppState State => McpAppState.Idle;

    /// <summary>The arrangement the editor shows, or null when none (<c>get_selection</c>).</summary>
    Arrangement? ShownArrangement => null;

    /// <summary>The charter's selection on <see cref="ShownArrangement" />, or null when the app gives none (<c>get_selection</c>).</summary>
    ISelectionService? Selection => null;
}

/// <summary>What the app is doing, as <c>ping</c> reports it.</summary>
public enum McpAppState
{
    /// <summary>Nothing running: reads and proposals are answered at once.</summary>
    Idle = 0,

    /// <summary>A long command or a save is running (a task in the status bar), or the UI thread does not answer.</summary>
    Busy = 1,

    /// <summary>A dialog is open: the charter has to close it before an edit can be applied.</summary>
    Dialog = 2
}
