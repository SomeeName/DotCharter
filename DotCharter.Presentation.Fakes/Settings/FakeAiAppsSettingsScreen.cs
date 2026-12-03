using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Contracts.Settings;

namespace DotCharter.Presentation.Fakes.Settings;

/// <summary>A services-free AI apps (MCP) tab in every state the screen can be in.</summary>
public sealed class FakeAiAppsSettingsScreen : ObservableObject, IAiAppsSettingsScreen
{
    private bool _enabled;

    private FakeAiAppsSettingsScreen()
    {
        CopyClaudeCodeCommand = new RelayCommand(() => { });
        CopyClaudeDesktopCommand = new RelayCommand(() => { });
        DisconnectAllCommand = new RelayCommand(() => { });
    }

    public static IReadOnlyList<FakeVariant<IAiAppsSettingsScreen>> Variants { get; } =
    [
        new(FakeVariantNames.Default, Default),
        new(FakeVariantNames.Empty, Empty),
        new(FakeVariantNames.LongText, LongText),
        new("Waiting", Waiting),
        new("Connected", Connected),
        new("Error", Error)
    ];

    /// <summary>The first-run state: off, so no AI app can connect.</summary>
    public static FakeAiAppsSettingsScreen Default() => new() { StatusText = "Off." };

    /// <summary>Off, with the setup path empty: a build that found no bridge exe.</summary>
    public static FakeAiAppsSettingsScreen Empty() => new() { StatusText = "Off.", BridgePath = "" };

    public static FakeAiAppsSettingsScreen Waiting() =>
        new() { _enabled = true, StatusText = "On. Waiting for an AI app to connect." };

    public static FakeAiAppsSettingsScreen Connected() =>
        new()
        {
            _enabled = true,
            StatusText = "Connected: claude-code, Claude Desktop",
            CanDisconnect = true,
            NoteText = "Copied. Run it in a terminal, then start Claude Code."
        };

    /// <summary>Another DotCharter window already holds the pipe.</summary>
    public static FakeAiAppsSettingsScreen Error() =>
        new()
        {
            _enabled = true,
            StatusText = "Another DotCharter window already lets AI apps in.",
            IsStatusError = true
        };

    public static FakeAiAppsSettingsScreen LongText() =>
        new()
        {
            _enabled = true,
            StatusText = "Verbunden: ein-sehr-langer-ki-client-name-der-nicht-umbricht, 非常に長いAIアプリの名前のテストケースです",
            CanDisconnect = true,
            BridgePath = @"D:\Spiele\Donaudampfschifffahrtsgesellschaft\Sehr langer Installationsordner\DotCharter\app\DotCharter.McpBridge.exe",
            NoteText = "Kopiert. Füge es in claude_desktop_config.json ein und starte Claude Desktop neu."
        };

    public bool IsGroupVisible => true;

    public bool IsEnabledRowVisible => true;

    public bool IsSetupRowVisible => true;

    public bool Enabled
    {
        get => _enabled;
        set => SetProperty(ref _enabled, value);
    }

    public string StatusText { get; private init; } = "";

    public bool IsStatusError { get; private init; }

    public string BridgePath { get; private init; } = @"C:\Program Files\DotCharter\app\DotCharter.McpBridge.exe";

    public ICommand CopyClaudeCodeCommand { get; }

    public ICommand CopyClaudeDesktopCommand { get; }

    public ICommand DisconnectAllCommand { get; }

    public bool CanDisconnect { get; private init; }

    public string NoteText { get; private init; } = "";

    public bool HasNote => NoteText.Length > 0;
}
