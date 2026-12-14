using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using DotCharter.Mcp;
using DotCharter.McpBridge;
using DotCharter.Services.Editing.Quality;
using DotCharter.Tests.Services.Editing.Proposals;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     The pipe host and the real <c>DotCharter.McpBridge.exe</c>: the bridge is started as a
///     hidden process with redirected stdio, as an AI app starts it, against a host on a unique
///     test pipe. Every wait is for the event itself (a connect, an answer, an exit, a file);
///     <see cref="Bound" /> only catches a real hang, so a slow or loaded machine never fails a test.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class McpPipeBridgeTests
{
    // Generous on purpose: under a full gate run, starting the bridge exe and its first
    // answer took longer than the old 20 s ceiling. A real hang still fails, just later.
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(120);

    private const string InitializeRequest =
        """{"jsonrpc":"2.0","id":7,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"t","version":"1"}}}""";

    [Fact]
    public async Task The_pipe_allows_the_current_user_alone_and_denies_the_network()
    {
        await using var host = NewHost(UniqueName());
        Assert.Equal(McpPipeStart.Started, host.Start());

        await using var client = new NamedPipeClientStream(".", host.PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await client.ConnectAsync(Bound, Token);
        var acl = client.GetAccessControl();

        using var me = WindowsIdentity.GetCurrent();
        Assert.Equal(me.Owner, acl.GetOwner(typeof(SecurityIdentifier)));
        Assert.True(acl.AreAccessRulesProtected, "the pipe's ACL inherits rules");
        var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
        var network = new SecurityIdentifier(WellKnownSidType.NetworkSid, null);
        Assert.Contains(rules, r => r.IdentityReference == network && r.AccessControlType == AccessControlType.Deny);
        var allowed = rules.Where(r => r.AccessControlType == AccessControlType.Allow).Select(r => r.IdentityReference).Distinct().ToList();
        Assert.Equal([me.User!], allowed);
    }

    [Fact]
    public async Task The_bridge_completes_initialize_and_the_tool_list_over_the_pipe()
    {
        // No override: the bridge derives the name from the data root, as a real launch does.
        var root = Path.Combine(Path.GetTempPath(), "dc-mcp-root-" + Guid.NewGuid().ToString("N"));
        await using var host = NewHost(McpPipeName.For(null, root, McpPipeName.CurrentUserSid()));
        Assert.Equal(McpPipeStart.Started, host.Start());

        using var bridge = StartBridge(dataRoot: root);
        try
        {
            await using var client = await ConnectClientAsync(bridge);
            var tools = await client.ListToolsAsync(cancellationToken: Token);
            Assert.Equal(ServerOf().ToolNames, tools.Select(t => t.Name).ToList());

            var project = await client.CallToolAsync("get_project", cancellationToken: Token);
            Assert.NotEqual(true, project.IsError);
            Assert.Contains("arrangements", string.Concat(project.Content.OfType<TextContentBlock>().Select(b => b.Text)));
            Assert.Equal(ChartProposalFixture.Client, Assert.Single(host.Clients).Name);
        }
        finally
        {
            Kill(bridge);
        }
    }

    [Fact]
    public async Task With_no_host_the_bridge_answers_a_json_rpc_error_and_exits_nonzero()
    {
        using var bridge = StartBridge(pipe: UniqueName());
        try
        {
            var (line, exit) = await SendFirstAndWaitAsync(bridge);

            Assert.Equal(BridgeExitCode.NotRunning, exit);
            using var answer = JsonDocument.Parse(line);
            Assert.Equal(7, answer.RootElement.GetProperty("id").GetInt32());
            Assert.Contains("DotCharter is not running", answer.RootElement.GetProperty("error").GetProperty("message").GetString());
        }
        finally
        {
            Kill(bridge);
        }
    }

    [Fact]
    public async Task A_pipe_whose_acl_refuses_this_user_is_refused_in_plain_words()
    {
        var name = UniqueName();
        using var me = WindowsIdentity.GetCurrent();
        var hostile = new PipeSecurity();
        hostile.SetOwner(me.Owner!);
        hostile.AddAccessRule(new PipeAccessRule(me.User!, PipeAccessRights.ReadWrite, AccessControlType.Deny));
        await using var squatter = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, 0, 0, hostile);

        using var bridge = StartBridge(pipe: name);
        try
        {
            var (line, exit) = await SendFirstAndWaitAsync(bridge);

            Assert.Equal(BridgeExitCode.AccessRefused, exit);
            Assert.Contains("refused", line, StringComparison.Ordinal);
        }
        finally
        {
            Kill(bridge);
        }
    }

    [Fact]
    public async Task A_second_host_on_the_same_name_is_told_it_is_in_use()
    {
        var name = UniqueName();
        await using var first = NewHost(name);
        await using var second = NewHost(name);

        Assert.Equal(McpPipeStart.Started, first.Start());
        Assert.Equal(McpPipeStart.InUse, second.Start());
        Assert.False(second.IsRunning);
    }

    [Fact]
    public async Task The_bridge_exits_when_the_host_stops_and_a_new_bridge_reaches_the_restarted_host()
    {
        var name = UniqueName();
        await using var host = NewHost(name);
        Assert.Equal(McpPipeStart.Started, host.Start());

        using var before = StartBridge(pipe: name);
        try
        {
            await using (var client = await ConnectClientAsync(before))
            {
                await client.ListToolsAsync(cancellationToken: Token);
                await host.StopAsync();
                Assert.False(host.IsRunning);
                using var wait = new CancellationTokenSource(Bound);
                await before.WaitForExitAsync(wait.Token);
                Assert.Equal(BridgeExitCode.Ok, before.ExitCode);
            }
        }
        finally
        {
            Kill(before);
        }

        Assert.Equal(McpPipeStart.Started, host.Start());
        using var after = StartBridge(pipe: name);
        try
        {
            await using var client = await ConnectClientAsync(after);
            Assert.NotEmpty(await client.ListToolsAsync(cancellationToken: Token));

            await host.DisconnectAllAsync();
            using var wait = new CancellationTokenSource(Bound);
            await after.WaitForExitAsync(wait.Token);
            Assert.Empty(host.Clients);
            Assert.True(host.IsRunning);
        }
        finally
        {
            Kill(after);
        }
    }

    [Fact]
    public async Task After_the_app_quits_the_bridge_reconnects_and_announces_a_changed_tool_list()
    {
        var name = UniqueName();
        var quitting = NewHost(name);
        Assert.Equal(McpPipeStart.Started, quitting.Start());
        using var bridge = StartBridge(pipe: name);
        try
        {
            await using var client = await ConnectClientAsync(bridge);
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var handler = client.RegisterNotificationHandler(NotificationMethods.ToolListChangedNotification, (_, _) =>
            {
                changed.TrySetResult();
                return ValueTask.CompletedTask;
            });
            var before = await client.ListToolsAsync(cancellationToken: Token);

            // The app quits as it does for an update: no goodbye, so the bridge stays and waits.
            await quitting.ReleaseAsync();
            var away = await Assert.ThrowsAnyAsync<Exception>(async () => await client.CallToolAsync("get_project", cancellationToken: Token));
            Assert.Contains("DotCharter closed", away.Message, StringComparison.Ordinal);
            Assert.False(bridge.HasExited);

            // The newer app serves one more tool.
            var newer = ServerOf();
            newer.SetAddOnTools("newer", [NewerTool()]);
            await using var restarted = new McpPipeHost(newer, name);
            Assert.Equal(McpPipeStart.Started, restarted.Start());
            await changed.Task.WaitAsync(Bound, Token);

            var after = await client.ListToolsAsync(cancellationToken: Token);
            Assert.Equal([.. before.Select(t => t.Name), "newer_tool"], after.Select(t => t.Name));
            Assert.NotEqual(true, (await client.CallToolAsync("get_project", cancellationToken: Token)).IsError);
            // The client's own initialize was replayed: the new app knows its name.
            Assert.Equal(ChartProposalFixture.Client, Assert.Single(restarted.Clients).Name);
        }
        finally
        {
            Kill(bridge);
            await quitting.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_waiting_bridge_in_an_install_frees_its_exe_for_the_update()
    {
        var root = Path.Combine(Path.GetTempPath(), "dc-mcp-install-" + Guid.NewGuid().ToString("N"));
        var app = Directory.CreateDirectory(Path.Combine(root, "app")).FullName;
        await File.WriteAllTextAsync(Path.Combine(root, "DotCharter.exe"), "launcher", Token);
        foreach (var file in Directory.EnumerateFiles(AppContext.BaseDirectory, "DotCharter.McpBridge.*"))
            File.Copy(file, Path.Combine(app, Path.GetFileName(file)));
        var exe = Path.Combine(app, "DotCharter.McpBridge.exe");
        var name = UniqueName();
        var quitting = NewHost(name);
        Assert.Equal(McpPipeStart.Started, quitting.Start());
        using var bridge = StartBridge(pipe: name, exe: exe);
        try
        {
            await using var client = await ConnectClientAsync(bridge);
            await client.ListToolsAsync(cancellationToken: Token);
            Assert.Throws<IOException>(() => File.WriteAllText(exe, "update"));

            await quitting.ReleaseAsync();
            var deadline = DateTime.UtcNow + Bound;
            while ((Directory.GetFiles(app, "DotCharter.McpBridge.exe.*.old").Length == 0 || !File.Exists(exe)) && DateTime.UtcNow < deadline)
                await Task.Delay(50, Token);
            Assert.Single(Directory.GetFiles(app, "DotCharter.McpBridge.exe.*.old"));
            File.WriteAllText(exe, "update");
            Assert.False(bridge.HasExited);
        }
        finally
        {
            Kill(bridge);
            await quitting.DisposeAsync();
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A file the killed bridge still mapped; the temp folder is cleaned later.
            }
        }
    }

    [Fact]
    public void The_pipe_name_is_per_user_and_per_data_root()
    {
        const string sid = "S-1-5-21-1-2-3-1001";
        Assert.Equal("DotCharter.Mcp." + sid, McpPipeName.For(null, null, sid));
        Assert.Equal("DotCharter.Mcp." + sid, McpPipeName.For("  ", " ", sid));
        Assert.NotEqual(McpPipeName.For(null, null, sid), McpPipeName.For(null, null, "S-1-5-21-1-2-3-1002"));

        var a = McpPipeName.For(null, @"C:\Temp\run-a", sid);
        Assert.StartsWith("DotCharter.Mcp." + sid + ".", a, StringComparison.Ordinal);
        Assert.NotEqual(a, McpPipeName.For(null, @"C:\Temp\run-b", sid));
        Assert.Equal(a, McpPipeName.For(null, "\"c:\\temp\\RUN-A\\\"", sid));
        Assert.Equal("test-pipe", McpPipeName.For(" test-pipe ", @"C:\Temp\run-a", sid));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string UniqueName() => "DotCharter.Mcp.Test." + Guid.NewGuid().ToString("N");

    private static DotCharterMcpServer ServerOf()
    {
        var fixture = new ChartProposalFixture();
        return new DotCharterMcpServer(new TestUiDispatcher(), new FakeOpenChart { Project = fixture.Project }, fixture.Host,
            new ChartQualityReporter(new ArrangementValidationService(new FakeAppLogger())));
    }

    private static McpPipeHost NewHost(string name) => new(ServerOf(), name);

    private static McpAddOnTool NewerTool() => new("newer_tool", "A tool only the newer app serves.",
        JsonDocument.Parse("""{"type":"object","properties":{},"additionalProperties":false}""").RootElement.Clone(), true,
        _ => Task.FromResult(JsonDocument.Parse("{}").RootElement.Clone()));

    private static Process StartBridge(string? pipe = null, string? dataRoot = null, string? exe = null)
    {
        exe ??= Path.Combine(AppContext.BaseDirectory, "DotCharter.McpBridge.exe");
        Assert.True(File.Exists(exe), $"no bridge exe at {exe}");
        var config = Path.ChangeExtension(exe, ".runtimeconfig.json");
        Assert.True(File.Exists(config), $"the bridge exe cannot start without {config}");
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        info.Environment.Remove(McpPipeName.OverrideVariable);
        info.Environment.Remove(McpPipeName.DataRootVariable);
        if (pipe is not null) info.Environment[McpPipeName.OverrideVariable] = pipe;
        if (dataRoot is not null) info.Environment[McpPipeName.DataRootVariable] = dataRoot;
        var process = Process.Start(info)!;
        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        return process;
    }

    private static async Task<McpClient> ConnectClientAsync(Process bridge)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(Token);
        wait.CancelAfter(Bound);
        return await McpClient.CreateAsync(
            new StreamClientTransport(bridge.StandardInput.BaseStream, bridge.StandardOutput.BaseStream),
            // The SDK's own initialize timeout (60 s by default) is a second clock; Bound replaces it.
            new McpClientOptions
            {
                ClientInfo = new Implementation { Name = ChartProposalFixture.Client, Version = "1.0" },
                InitializationTimeout = Bound
            },
            cancellationToken: wait.Token);
    }

    private static async Task<(string Line, int Exit)> SendFirstAndWaitAsync(Process bridge)
    {
        var request = Encoding.UTF8.GetBytes(InitializeRequest + "\n");
        await bridge.StandardInput.BaseStream.WriteAsync(request, Token);
        await bridge.StandardInput.BaseStream.FlushAsync(Token);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(Token);
        wait.CancelAfter(Bound);
        var line = await bridge.StandardOutput.ReadLineAsync(wait.Token) ?? "";
        await bridge.WaitForExitAsync(wait.Token);
        return (line, bridge.ExitCode);
    }

    private static void Kill(Process process)
    {
        if (!process.HasExited) process.Kill();
        process.WaitForExit(5000);
    }
}
