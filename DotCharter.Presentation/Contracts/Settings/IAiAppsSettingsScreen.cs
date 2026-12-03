using System.ComponentModel;
using System.Windows.Input;

namespace DotCharter.Presentation.Contracts.Settings;

/// <summary>
///     Settings ▸ Online &amp; AI ▸ AI apps (MCP): the switch that lets an AI app read the open chart
///     and propose edits, what is connected now, and the setup to copy into Claude Code or Claude
///     Desktop. Off by default; while it is off nothing is open for an AI app to reach.
/// </summary>
public interface IAiAppsSettingsScreen : INotifyPropertyChanged
{
    bool IsGroupVisible { get; }

    bool IsEnabledRowVisible { get; }

    bool IsSetupRowVisible { get; }

    /// <summary>The setting: AI apps may connect. Applied on Save, like every other setting.</summary>
    bool Enabled { get; set; }

    /// <summary>Off, waiting, the connected apps by name, or why it cannot be on.</summary>
    string StatusText { get; }

    bool IsStatusError { get; }

    /// <summary>The full path of the bridge exe the copied setup starts.</summary>
    string BridgePath { get; }

    ICommand CopyClaudeCodeCommand { get; }

    ICommand CopyClaudeDesktopCommand { get; }

    /// <summary>Closes every connected AI app; the server stays on.</summary>
    ICommand DisconnectAllCommand { get; }

    bool CanDisconnect { get; }

    /// <summary>What a copy button just did; empty before any is pressed.</summary>
    string NoteText { get; }

    bool HasNote { get; }
}
