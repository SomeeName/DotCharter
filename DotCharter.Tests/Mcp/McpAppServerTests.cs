using System.IO.Pipes;
using System.Runtime.Versioning;
using DotCharter.Mcp;
using DotCharter.Services.Editing.Quality;
using DotCharter.Services.Online.AiApps;
using DotCharter.Tests.Services.Editing.Proposals;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     The settings page's handle on the pipe host (<see cref="McpAppServer" />): the setting off
///     means no pipe exists, on opens it, off again closes it and every client on it; connected
///     clients show by the name they sent; each step is logged under the Mcp category.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class McpAppServerTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task Off_means_no_pipe_on_opens_it_and_off_again_closes_it_and_its_clients()
    {
        var name = "DotCharter.Mcp.Test." + Guid.NewGuid().ToString("N");
        var logger = new FakeAppLogger();
        await using var host = new McpPipeHost(ServerOf(), name);
        var server = new McpAppServer(host, logger, @"C:\x\DotCharter.McpBridge.exe");

        Assert.False(server.IsRunning);
        Assert.False(PipeExists(name));

        Assert.Equal(AiAppServerStart.Started, await server.ApplyAsync(true));
        Assert.True(PipeExists(name));

        var introduced = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.ClientsChanged += (_, _) =>
        {
            if (server.Clients.Any(c => c.Name == "test-client")) introduced.TrySetResult();
        };
        var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(Token).WaitAsync(Bound, Token);
        await using var client = await McpClient.CreateAsync(new StreamClientTransport(pipe, pipe),
            new McpClientOptions { ClientInfo = new Implementation { Name = "test-client", Version = "2.0" } },
            cancellationToken: Token).WaitAsync(Bound, Token);
        await introduced.Task.WaitAsync(Bound, Token);
        Assert.Equal([new AiAppClient("test-client", "2.0")], server.Clients);

        Assert.Null(await server.ApplyAsync(false));
        Assert.False(server.IsRunning);
        Assert.False(PipeExists(name));
        Assert.Empty(server.Clients);

        var messages = logger.Entries.Where(e => e.Category == AppLogCategory.Mcp).Select(e => e.Message).ToList();
        Assert.Contains(messages, m => m.StartsWith("AI apps turned on", StringComparison.Ordinal));
        Assert.Contains(messages, m => m == "AI app connected: test-client 2.0.");
        Assert.Contains(messages, m => m == "AI app left: test-client 2.0.");
        // The connection had no name until its handshake; that is not a client leaving (#1145).
        Assert.DoesNotContain(messages, m => m.StartsWith("AI app left: AI app", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.StartsWith("AI apps turned off", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_second_server_on_the_same_name_reports_in_use_and_opens_nothing()
    {
        var name = "DotCharter.Mcp.Test." + Guid.NewGuid().ToString("N");
        await using var firstHost = new McpPipeHost(ServerOf(), name);
        await using var secondHost = new McpPipeHost(ServerOf(), name);
        var first = new McpAppServer(firstHost);
        var second = new McpAppServer(secondHost);

        Assert.Equal(AiAppServerStart.Started, first.Start());
        Assert.Equal(AiAppServerStart.InUse, second.Start());
        Assert.False(second.IsRunning);
        await first.StopAsync();
        Assert.False(PipeExists(name));
    }

    [Fact]
    public void The_bridge_path_is_the_exe_beside_the_app()
    {
        using var host = new McpPipeHost(ServerOf(), "DotCharter.Mcp.Test." + Guid.NewGuid().ToString("N"));
        var server = new McpAppServer(host);

        Assert.Equal(Path.Combine(AppContext.BaseDirectory, McpAppServer.BridgeFileName), server.BridgePath);
        Assert.True(File.Exists(server.BridgePath), $"no bridge exe at {server.BridgePath}");
    }

    [Fact]
    public void The_open_chart_is_the_editors_project_and_the_level_it_shows()
    {
        var fixture = new ChartProposalFixture();
        var state = new ProjectState { ActiveProject = fixture.Project };
        var chart = new McpOpenChart(state);
        var arrangement = fixture.Project.Arrangements[0];

        Assert.Same(fixture.Project, chart.Project);
        state.ActiveArrangement = arrangement;
        state.ActiveLevel = arrangement.Levels[0];
        Assert.Equal(0, chart.ShownLevel(arrangement));

        state.ActiveProject = null;
        Assert.Null(chart.Project);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static bool PipeExists(string name) =>
        Directory.GetFiles(@"\\.\pipe\").Any(p => string.Equals(Path.GetFileName(p), name, StringComparison.OrdinalIgnoreCase));

    private static DotCharterMcpServer ServerOf()
    {
        var fixture = new ChartProposalFixture();
        return new DotCharterMcpServer(new TestUiDispatcher(), new FakeOpenChart { Project = fixture.Project }, fixture.Host,
            new ChartQualityReporter(new ArrangementValidationService(new FakeAppLogger())));
    }
}
