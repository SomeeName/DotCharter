using DotCharter.Presentation.Screens.Settings;
using DotCharter.Services.Online.AiApps;

namespace DotCharter.Tests.Presentation.Settings;

/// <summary>
///     Settings ▸ Online &amp; AI ▸ AI apps (MCP): off by default, the setting round-trips through
///     <c>AppConfig.McpEnabled</c>, Save turns the server on and off to match, the status names the
///     connected apps, and both copy buttons put the real bridge path on the clipboard.
/// </summary>
public sealed class AiAppsSettingsViewModelTests
{
    private const string Bridge = @"C:\Program Files\DotCharter\app\DotCharter.McpBridge.exe";

    [Fact]
    public void It_is_off_by_default_and_the_server_stays_closed()
    {
        var (vm, _, server, _) = Build();
        vm.Load();

        Assert.False(vm.Enabled);
        Assert.False(server.IsRunning);
        Assert.Equal(0, server.Starts);
        Assert.Equal("Off.", vm.StatusText);
    }

    [Fact]
    public async Task Save_writes_the_setting_and_turns_the_server_on_then_off()
    {
        var (vm, config, server, _) = Build();
        vm.Load();

        vm.Enabled = true;
        Assert.Equal(["aiApps.Enabled"], vm.UnsavedSettings);
        vm.Save();
        await vm.Applying;
        Assert.True(config.LoadAppConfig().McpEnabled);
        Assert.True(server.IsRunning);
        Assert.Empty(vm.UnsavedSettings);
        Assert.Equal("On. Waiting for an AI app to connect.", vm.StatusText);

        vm.Enabled = false;
        vm.Save();
        await vm.Applying;
        Assert.False(config.LoadAppConfig().McpEnabled);
        Assert.False(server.IsRunning);
        Assert.Equal(1, server.Stops);
        Assert.Equal("Off.", vm.StatusText);
    }

    [Fact]
    public void Load_reads_the_setting_back()
    {
        var (vm, config, _, _) = Build();
        var saved = config.LoadAppConfig();
        saved.McpEnabled = true;
        config.SaveAppConfig(saved);

        vm.Load();

        Assert.True(vm.Enabled);
        Assert.Empty(vm.UnsavedSettings);
    }

    [Fact]
    public async Task Another_window_holding_the_pipe_shows_as_an_error()
    {
        var (vm, _, server, _) = Build();
        server.Answer = AiAppServerStart.InUse;
        vm.Load();

        vm.Enabled = true;
        vm.Save();
        await vm.Applying;

        Assert.True(vm.IsStatusError);
        Assert.Equal("Another DotCharter window already lets AI apps in.", vm.StatusText);
    }

    [Fact]
    public async Task Connected_apps_show_by_name_and_disconnect_all_closes_them()
    {
        var (vm, _, server, _) = Build();
        server.Start();
        vm.Load();

        server.Connect(new AiAppClient("claude-code", "2.1"), new AiAppClient(null, null));

        Assert.Equal("Connected: claude-code, AI app", vm.StatusText);
        Assert.True(vm.CanDisconnect);
        await vm.DisconnectAllCommand.ExecuteAsync(null);
        Assert.Equal(1, server.Disconnects);
        Assert.False(vm.CanDisconnect);
        Assert.Equal("On. Waiting for an AI app to connect.", vm.StatusText);
    }

    [Fact]
    public async Task Both_copy_buttons_put_the_real_bridge_path_on_the_clipboard()
    {
        var (vm, _, _, clipboard) = Build();
        vm.Load();

        Assert.Equal(Bridge, vm.BridgePath);
        await vm.CopyClaudeCodeCommand.ExecuteAsync(null);
        Assert.Equal($"claude mcp add dotcharter -- \"{Bridge}\"", clipboard.Text);
        Assert.True(vm.HasNote);

        await vm.CopyClaudeDesktopCommand.ExecuteAsync(null);
        var json = System.Text.Json.JsonDocument.Parse(clipboard.Text!);
        Assert.Equal(Bridge, json.RootElement.GetProperty("mcpServers").GetProperty("dotcharter").GetProperty("command").GetString());
    }

    [Fact]
    public void The_search_hides_the_rows_that_do_not_match()
    {
        var (vm, _, _, _) = Build();
        vm.Load();

        vm.ApplySearch("Claude");
        Assert.True(vm.IsGroupVisible);

        vm.ApplySearch("zzzz-no-such-row");
        Assert.False(vm.IsGroupVisible);
        Assert.False(vm.IsEnabledRowVisible);
        Assert.False(vm.IsSetupRowVisible);

        vm.ApplySearch("");
        Assert.True(vm.IsEnabledRowVisible && vm.IsSetupRowVisible);
    }

    private static (AiAppsSettingsViewModel Vm, FakeConfigurationService Config, FakeAiAppServer Server, StubClipboard Clipboard) Build()
    {
        var config = new FakeConfigurationService();
        var server = new FakeAiAppServer();
        var clipboard = new StubClipboard();
        var vm = new AiAppsSettingsViewModel(config, FakeLocalization.English(), new TestUiDispatcher(), server, clipboard, new FakeAppLogger());
        return (vm, config, server, clipboard);
    }

    /// <summary>An in-memory server: records starts, stops and disconnects and holds a client list.</summary>
    internal sealed class FakeAiAppServer : IAiAppServer
    {
        private List<AiAppClient> _clients = [];

        public AiAppServerStart Answer { get; set; } = AiAppServerStart.Started;

        public int Starts { get; private set; }

        public int Stops { get; private set; }

        public int Disconnects { get; private set; }

        public bool IsRunning { get; private set; }

        public IReadOnlyList<AiAppClient> Clients => _clients;

        public string BridgePath => Bridge;

        public event EventHandler? ClientsChanged;

        public AiAppServerStart Start()
        {
            Starts++;
            if (Answer != AiAppServerStart.InUse) IsRunning = true;
            return Answer;
        }

        public Task StopAsync()
        {
            Stops++;
            IsRunning = false;
            _clients = [];
            return Task.CompletedTask;
        }

        public Task ReleaseAsync() => StopAsync();

        public Task DisconnectAllAsync()
        {
            Disconnects++;
            _clients = [];
            ClientsChanged?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        public void Connect(params AiAppClient[] clients)
        {
            _clients = [.. clients];
            ClientsChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
