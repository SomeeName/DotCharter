using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Settings;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Services.Online.AiApps;
using DotCharter.Tone.Diagnostics;
using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Infrastructure.Shell;
using DotCharter.Tone.Logging;

namespace DotCharter.Presentation.Screens.Settings;

/// <summary>
///     Settings ▸ Online &amp; AI ▸ AI apps (MCP). The switch is <c>AppConfig.McpEnabled</c>; Save writes
///     it and turns the server on or off to match (<see cref="AiAppServerSetting.ApplyAsync" />), so off
///     closes the pipe and every bridge on it.
/// </summary>
public sealed partial class AiAppsSettingsViewModel : ObservableObject,
    IAiAppsSettingsScreen, ISettingsTab, ISettingsChangeSource, IDisposable
{
    private readonly IConfigurationService _config;
    private readonly ILocalizationService _localization;
    private readonly IUiDispatcher _dispatcher;
    private readonly IAiAppServer _server;
    private readonly ISystemClipboard _clipboard;
    private readonly IAppLogger _logger;
    private static readonly string[] Tracked = [nameof(Enabled)];

    private readonly SettingsChangeSet _changes = new();
    private bool _inUse;

    public AiAppsSettingsViewModel(
        IConfigurationService config,
        ILocalizationService localization,
        IUiDispatcher dispatcher,
        IAiAppServer server,
        ISystemClipboard clipboard,
        IAppLogger logger)
    {
        _config = config;
        _localization = localization;
        _dispatcher = dispatcher;
        _server = server;
        _clipboard = clipboard;
        _logger = logger;
        _server.ClientsChanged += OnClientsChanged;

        _changes.TrackProperties(this, "aiApps.", Tracked);
        _changes.Rebaseline();
        RefreshStatus();
    }

    [ObservableProperty] private bool _enabled;

    [ObservableProperty] private bool _isGroupVisible = true;

    [ObservableProperty] private bool _isEnabledRowVisible = true;

    [ObservableProperty] private bool _isSetupRowVisible = true;

    [ObservableProperty] private string _statusText = "";

    [ObservableProperty] private bool _isStatusError;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DisconnectAllCommand))]
    private bool _canDisconnect;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    private string _noteText = "";

    public string BridgePath => _server.BridgePath;

    public bool HasNote => NoteText.Length > 0;

    ICommand IAiAppsSettingsScreen.CopyClaudeCodeCommand => CopyClaudeCodeCommand;

    ICommand IAiAppsSettingsScreen.CopyClaudeDesktopCommand => CopyClaudeDesktopCommand;

    ICommand IAiAppsSettingsScreen.DisconnectAllCommand => DisconnectAllCommand;

    public string Key => SettingsTabKeys.AiApps;

    public Type? Screen => typeof(IAiAppsSettingsScreen);

    public IReadOnlyList<string> UnsavedSettings => _changes.Differences();

    public IReadOnlyList<SettingsSearchGroup> SearchGroups =>
    [
        new(_localization["AiApps_Title"], _localization["AiApps_Subtitle"],
        [
            new("aiApps.enabled", _localization["AiApps_Enable"], _localization["AiApps_EnableHint"]),
            new("aiApps.setup", _localization["AiApps_Setup"], _localization["AiApps_SetupHint"])
        ])
    ];

    /// <summary>The text "Copy for Claude Code" puts on the clipboard.</summary>
    public string ClaudeCodeSnippet => AiAppSnippets.ClaudeCode(BridgePath);

    /// <summary>The text "Copy for Claude Desktop" puts on the clipboard.</summary>
    public string ClaudeDesktopSnippet => AiAppSnippets.ClaudeDesktop(BridgePath);

    /// <summary>The last on/off Save started; complete when nothing is pending.</summary>
    public Task Applying { get; private set; } = Task.CompletedTask;

    public void Load()
    {
        Enabled = _config.LoadAppConfig().McpEnabled;
        NoteText = "";
        RefreshStatus();
        Rebaseline();
    }

    public void Save()
    {
        var config = _config.LoadAppConfig();
        if (config.McpEnabled != Enabled)
        {
            config.McpEnabled = Enabled;
            _config.SaveAppConfig(config);
            _logger.Info(AppLogCategory.Settings, $"AI apps (MCP) set to {(Enabled ? "on" : "off")}.");
        }

        if (_server.IsRunning != Enabled) Applying = ApplyAsync(Enabled);
        Rebaseline();
    }

    public void Revert() => Load();

    public void Reset() => Load();

    public void Rebaseline()
    {
        _changes.Rebaseline();
        OnPropertyChanged(nameof(UnsavedSettings));
    }

    public void ApplySearch(string query)
    {
        var group = SearchGroups[0];
        var has = query.Length > 0;
        var groupMatches = has && SettingsSearch.GroupMatches(group, query);
        var kept = group.Rows.Select(r => !has || groupMatches || SettingsSearch.RowMatches(r, query)).ToList();

        IsEnabledRowVisible = kept[0];
        IsSetupRowVisible = kept[1];
        IsGroupVisible = !has || kept.Any(v => v);
    }

    public void Dispose() => _server.ClientsChanged -= OnClientsChanged;

    partial void OnEnabledChanged(bool value) => OnPropertyChanged(nameof(UnsavedSettings));

    private async Task ApplyAsync(bool enabled)
    {
        var result = await _server.ApplyAsync(enabled).ConfigureAwait(true);
        _inUse = result == AiAppServerStart.InUse;
        RefreshStatus();
    }

    [RelayCommand]
    private Task CopyClaudeCodeAsync() => CopyAsync(ClaudeCodeSnippet, "AiApps_CopiedClaudeCode");

    [RelayCommand]
    private Task CopyClaudeDesktopAsync() => CopyAsync(ClaudeDesktopSnippet, "AiApps_CopiedClaudeDesktop");

    [RelayCommand(CanExecute = nameof(CanDisconnect))]
    private async Task DisconnectAllAsync()
    {
        await _server.DisconnectAllAsync().ConfigureAwait(true);
        RefreshStatus();
    }

    private async Task CopyAsync(string text, string noteKey)
    {
        await _clipboard.SetTextAsync(text).ConfigureAwait(true);
        NoteText = _localization[noteKey];
    }

    private void OnClientsChanged(object? sender, EventArgs e) => _dispatcher.PostNormal(RefreshStatus);

    private void RefreshStatus()
    {
        var clients = _server.Clients;
        CanDisconnect = clients.Count > 0;
        IsStatusError = _inUse && !_server.IsRunning;
        StatusText = _server switch
        {
            { IsRunning: false } when _inUse => _localization["AiApps_Status_InUse"],
            { IsRunning: false } => _localization["AiApps_Status_Off"],
            _ when clients.Count == 0 => _localization["AiApps_Status_Waiting"],
            _ => _localization.Format("AiApps_Status_Connected",
                string.Join(", ", clients.Select(c => c.Name ?? _localization["AiApps_UnnamedClient"])))
        };
    }
}
