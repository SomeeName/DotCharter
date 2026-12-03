using System.IO.Pipelines;
using System.Text.Json;
using DotCharter.Mcp;
using DotCharter.Services.Editing.Quality;
using DotCharter.Tests.Services.Editing.Proposals;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     A real MCP client talking to <see cref="DotCharterMcpServer" /> in process: two in-memory
///     pipes stand in for stdin and stdout, so the whole protocol runs with no process and no pipe
///     name. The chart is <see cref="ChartProposalFixture" />.
/// </summary>
internal sealed class McpTestRig : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private McpServer? _server;
    private Task? _run;

    private McpTestRig(ChartProposalFixture fixture)
    {
        Fixture = fixture;
        Chart = new FakeOpenChart { Project = fixture.Project };
        Server = new DotCharterMcpServer(new TestUiDispatcher(), Chart, fixture.Host,
            new ChartQualityReporter(new ArrangementValidationService(new FakeAppLogger())));
    }

    public ChartProposalFixture Fixture { get; }
    public FakeOpenChart Chart { get; }
    public DotCharterMcpServer Server { get; }
    public McpClient Client { get; private set; } = null!;

    public static async Task<McpTestRig> StartAsync(ChartProposalFixture? fixture = null)
    {
        var rig = new McpTestRig(fixture ?? new ChartProposalFixture());
        var toServer = new Pipe();
        var toClient = new Pipe();
        rig._server = rig.Server.Create(new StreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream()));
        rig._run = rig._server.RunAsync(rig._stop.Token);
        rig.Client = await McpClient.CreateAsync(
            new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()),
            new McpClientOptions { ClientInfo = new Implementation { Name = ChartProposalFixture.Client, Version = "1.0" } },
            cancellationToken: TestContext.Current.CancellationToken);
        return rig;
    }

    /// <summary>Calls a tool and returns its result (the text and whether it is a tool error).</summary>
    public async Task<(string Text, bool IsError)> CallAsync(string tool, object? arguments = null)
    {
        var args = arguments is null
            ? []
            : JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(arguments))!;
        var result = await Client.CallToolAsync(tool, args, cancellationToken: TestContext.Current.CancellationToken);
        var text = string.Concat(result.Content.OfType<TextContentBlock>().Select(b => b.Text));
        return (text, result.IsError == true);
    }

    /// <summary>Calls a tool that must succeed and returns its JSON.</summary>
    public async Task<JsonElement> ReadAsync(string tool, object? arguments = null)
    {
        var (text, isError) = await CallAsync(tool, arguments);
        Assert.False(isError, $"{tool} answered a tool error: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await _stop.CancelAsync();
        if (_server is not null) await _server.DisposeAsync();
        if (_run is not null)
        {
            try
            {
                await _run;
            }
            catch (OperationCanceledException)
            {
                // The run ends by cancellation; that is the normal way out.
            }
        }

        _stop.Dispose();
    }
}

/// <summary>The editor's open chart, settable by a test.</summary>
internal sealed class FakeOpenChart : IMcpOpenChart
{
    public ChartProject? Project { get; set; }

    public int Shown { get; set; }

    public int ShownLevel(Arrangement arrangement) => Shown;
}
