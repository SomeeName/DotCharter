using System.IO.Pipelines;
using System.Text.Json;
using DotCharter.Mcp;
using DotCharter.Mcp.Tools;
using DotCharter.Services.Ai.Match;
using DotCharter.Services.Editing.Catalog;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Selection;
using DotCharter.Services.Editing.Quality;
using DotCharter.Services.Export;
using DotCharter.Services.Package.DcSong;
using DotCharter.Tests.Services.Editing.Proposals;
using DotCharter.Tone.Audio.Tonelab;
using DotCharter.Tone.Diagnostics;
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

    private McpTestRig(ChartProposalFixture fixture, IRocksmithProjectExporter? exporter = null, IMcpMixer? mixer = null, McpTempoSources? tempo = null,
        IPhraseCatalogService? riffs = null, IProjectMediaCommands? media = null, IDcSongExporter? dcSong = null, IUiDispatcher? ui = null,
        IOfflineRigHost? offlineRig = null, Func<AppConfig>? config = null, IMcpChartImages? images = null, IGameToneRenderer? gameTone = null,
        IGameToneSession? gameSession = null)
    {
        Fixture = fixture;
        Chart = new FakeOpenChart { Project = fixture.Project };
        Server = new DotCharterMcpServer(ui ?? new TestUiDispatcher(), Chart, fixture.Host,
            new ChartQualityReporter(new ArrangementValidationService(new FakeAppLogger())), exporter: exporter, mixer: mixer, tempoSources: tempo, riffs: riffs,
            media: media, dcSong: dcSong, offlineRig: offlineRig, config: config, images: images,
            gameTone: gameTone is null ? null : () => gameTone, gameSession: gameSession is null ? null : () => gameSession);
    }

    public ChartProposalFixture Fixture { get; }
    public FakeOpenChart Chart { get; }
    public DotCharterMcpServer Server { get; }
    public McpClient Client { get; private set; } = null!;

    public static async Task<McpTestRig> StartAsync(ChartProposalFixture? fixture = null, IRocksmithProjectExporter? exporter = null,
        IMcpMixer? mixer = null, McpTempoSources? tempo = null, IPhraseCatalogService? riffs = null, IProjectMediaCommands? media = null,
        IDcSongExporter? dcSong = null, IUiDispatcher? ui = null, TimeSpan? readTimeout = null,
        IOfflineRigHost? offlineRig = null, Func<AppConfig>? config = null, IMcpChartImages? images = null, IGameToneRenderer? gameTone = null,
        IGameToneSession? gameSession = null)
    {
        var rig = new McpTestRig(fixture ?? new ChartProposalFixture(), exporter, mixer, tempo, riffs, media, dcSong, ui, offlineRig, config, images, gameTone,
            gameSession);
        if (readTimeout is { } timeout) rig.Server.ReadTimeout = timeout;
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

    /// <summary>Reads every page of a read and returns the items of its <paramref name="list" /> in order.</summary>
    public async Task<List<JsonElement>> ReadListAsync(string tool, string list, object? arguments = null)
    {
        var args = arguments is null ? [] : JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(arguments))!;
        var items = new List<JsonElement>();
        for (var pages = 0; pages < 100; pages++)
        {
            var page = await ReadAsync(tool, args);
            items.AddRange(page.GetProperty(list).EnumerateArray());
            if (!page.TryGetProperty("nextCursor", out var next) || next.ValueKind != JsonValueKind.String) return items;
            args["cursor"] = next.GetString();
        }

        throw new InvalidOperationException($"{tool} did not end within 100 pages");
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

    public string ProjectPath { get; set; } = "";

    public string AudioFile { get; set; } = "";

    public double AudioLengthMs { get; set; }

    public McpAppState State { get; set; }

    public Arrangement? ShownArrangement { get; set; }

    public ISelectionService? Selection { get; set; }

    public int ShownLevel(Arrangement arrangement) => Shown;
}
