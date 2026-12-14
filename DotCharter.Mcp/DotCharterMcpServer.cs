using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using DotCharter.Core.Linking;
using DotCharter.Mcp.ToolGroups;
using DotCharter.Mcp.Tools;
using DotCharter.Services.Ai.Match;
using DotCharter.Services.Editing.Catalog;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;
using DotCharter.Services.Export;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Services.Package.DcSong;
using DotCharter.Tone.Diagnostics;
using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Logging;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace DotCharter.Mcp;

/// <summary>
///     DotCharter's MCP server: tools only (no resources, no prompts), so the widest set of clients
///     works with it. Read tools show the open chart; proposal tools hand edits to
///     <see cref="ChartProposalHost" />, which checks and holds them for the charter. There is no
///     apply tool: applying is the charter's alone. One server serves one client connection;
///     the client's name from its <c>initialize</c> message is the proposals' source.
/// </summary>
public sealed class DotCharterMcpServer
{
    /// <summary>The most bytes one request's arguments may have.</summary>
    public const int MaxRequestBytes = 256 * 1024;

    /// <summary>The source name of a client that sent no name.</summary>
    public const string UnnamedClient = "AI app";

    private const string CursorField = "cursor";
    private const string RequestIdField = "requestId";

    internal const string Instructions =
        "DotCharter is a guitar and bass chart editor. These tools read the chart that is open in it and propose edits. " +
        "Read first (get_project, then get_beats, get_structure, get_sounds and the others), then propose. " +
        "To analyse all arrangements together, start with arrangement_overview, then find_link_suggestions, get_link_groups, compare_structure, compare_tones, compare_chord_names, compare_fhp and diff_arrangements; to carry work from one arrangement to another, preview_sync, then propose_steps with copyEdits or copyStructure; to fix or generate, get_findings, then propose_steps with fixChart, exportFix, fixFinding, dlcBuilderFixes or a generate step; describe_op gives any step's fields and an example. " +
        "A proposal is never written into the chart by you: DotCharter checks it with its own rules and holds it, and the " +
        "charter accepts or rejects it in the app. A rejected proposal comes back with one {code, reason, at} row per problem, all of them at once, each at the spot to fix. " +
        "Every propose_ tool (and separate_stems) takes dryRun: true to run the same checks and get the full list without holding anything, plus wouldChange: the hand shapes (with template, frets and fingers), anchors and templates it would add or remove, and clearedFindings: the findings it would clear (code, at, message; also on a held one; not for tone proposals, which have no finding check). " +
        "A row about a chart finding names it (finding) and says what it means (meaning); get_finding_codes lists every code. " +
        "A long answer comes in pages: pass its nextCursor back as cursor to read on. " +
        "Every tool that changes something takes requestId: a resend with the same id returns the first answer and does nothing twice, so a call that timed out can be sent again. " +
        "Positions are quoted back exactly as read, in the grid spelling 'measure.beat' or 'measure.beat+n/d'. " +
        "Every proposal quotes the arrangement's revision, the tone's for a tone, or the project's for chart steps; after an edit, read again. " +
        "For tones read get_tones, get_tone and get_gear_catalog first: gear, knobs and ranges must come from that catalogue. " +
        "The export_ tools write only into the project's own export folder, replace a file of the same name there and return its path; they " +
        "are not proposals, cannot be undone, change no chart data, and are refused when no chart is open, the project has no file yet or the " +
        "chart may only be played. The set_ tools apply at once, as the Mixer tab does: app or session settings, not chart edits, so not " +
        "proposals and not undoable; fields left out stay, and each answers the mixer after the change.";

    private readonly IAppLogger? _logger;
    private readonly IReadOnlyList<McpToolEntry> _tools;
    private readonly IUiDispatcher _ui;
    private readonly IMcpOpenChart _chart;
    private readonly ChartProposalHost _proposals;
    private readonly McpToolDeps _deps;
    private readonly ChartScratchStore _scratches = new();
    private readonly McpRequestIds _requests = new();
    private readonly McpScratchTools _scratch;

    // A scratch's own read tools, built on its first read; they go when the scratch is closed or expires.
    private readonly ConditionalWeakTable<ChartScratch, IReadOnlyList<McpToolEntry>> _scratchTools = [];

    // The tool list each connected client last got, by its fingerprint, so a change is announced only where it differs.
    private readonly ConditionalWeakTable<McpServer, StrongBox<string?>> _listSeen = [];
    private readonly Dictionary<string, IReadOnlyList<McpToolEntry>> _addOns = new(StringComparer.Ordinal);
    private IReadOnlyList<McpToolEntry> _served;

    /// <summary>
    ///     How long a read waits for the app before it answers an error. Reads run on the UI thread; while a long command,
    ///     a save or a stuck dialog holds it, the read would otherwise wait for ever and hold the client with it.
    /// </summary>
    public TimeSpan ReadTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>How long <c>ping</c> waits for the UI thread before it answers that the app is busy.</summary>
    public TimeSpan PingWait { get; set; } = TimeSpan.FromSeconds(2);

    public DotCharterMcpServer(IUiDispatcher ui, IMcpOpenChart chart, ChartProposalHost proposals, ChartQualityReporter reporter,
        IAppLogger? logger = null, Func<MeasureContentOptions>? linkRule = null, Func<AppConfig>? config = null,
        IRocksmithProjectExporter? exporter = null, IMcpMixer? mixer = null, McpTempoSources? tempoSources = null,
        IPhraseCatalogService? riffs = null, IProjectMediaCommands? media = null, IDcSongExporter? dcSong = null, IOfflineRigHost? offlineRig = null, IMcpChartImages? images = null,
        Func<DotCharter.Tone.Audio.Tonelab.IGameToneRenderer?>? gameTone = null, Func<DotCharter.Tone.Audio.Tonelab.IGameToneSession?>? gameSession = null)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(chart);
        ArgumentNullException.ThrowIfNull(proposals);
        ArgumentNullException.ThrowIfNull(reporter);
        _logger = logger;
        _ui = ui;
        _chart = chart;
        _proposals = proposals;
        _deps = new McpToolDeps(reporter, linkRule ?? (() => MeasureContentOptions.Detection), exporter, mixer, tempoSources, riffs, dcSong, offlineRig, config, images, gameTone, gameSession);
        var tempo = new McpTempoTools(ui, chart, tempoSources, _deps.AudioFeatures);
        var propose = new McpProposalTools(proposals, ui, chart, reporter, logger, _deps.LinkRule, config, tempo, riffs, media);
        _scratch = new McpScratchTools(_scratches, ui, chart, propose, proposals.Operations);
        _tools = [.. Tools(chart, propose, tempo).Select(WithScratchArgument).Select(WithCallFields)];
        _served = _tools;
    }

    /// <summary>The open scratches, for tests.</summary>
    internal ChartScratchStore Scratches => _scratches;

    // The tools over one chart: the live one, or a scratch for its reads.
    private List<McpToolEntry> Tools(IMcpOpenChart chart, McpProposalTools propose, McpTempoTools tempo) =>
        McpToolGroups.Tools(new McpToolContext(_ui, chart, _chart, _proposals, _deps, propose, tempo, _scratch, () => PingWait));

    /// <summary>The tool names, in the order the tool list shows them.</summary>
    public IReadOnlyList<string> ToolNames => [.. Volatile.Read(ref _served).Select(t => t.Tool.Name)];

    /// <summary>The app's own tools by name with the tool group each comes from, in list order; add-on tools are not in it.</summary>
    internal IReadOnlyList<(string Group, string Tool)> ToolGroups => [.. _tools.Select(t => (t.Group, t.Tool.Name))];

    /// <summary>
    ///     Serves <paramref name="addOn" />'s tools after the app's own, replacing what that add-on served before. Every
    ///     connected client whose last tool list differs from the new one is sent <c>notifications/tools/list_changed</c>.
    /// </summary>
    public void SetAddOnTools(string addOn, IReadOnlyList<McpAddOnTool> tools)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(addOn);
        ArgumentNullException.ThrowIfNull(tools);
        lock (_addOns)
        {
            var taken = _tools.Concat(_addOns.Where(a => a.Key != addOn).SelectMany(a => a.Value)).Select(t => t.Tool.Name).ToHashSet(StringComparer.Ordinal);
            var clash = tools.Select(t => t.Name).FirstOrDefault(n => !taken.Add(n));
            if (clash is not null) throw new ArgumentException($"the tool name \"{clash}\" is already served", nameof(tools));
            _addOns[addOn] = [.. tools.Select(AddOnEntry)];
            PublishServed();
        }
    }

    /// <summary>Stops serving <paramref name="addOn" />'s tools, telling the clients as <see cref="SetAddOnTools" /> does.</summary>
    public void RemoveAddOnTools(string addOn)
    {
        lock (_addOns)
        {
            if (_addOns.Remove(addOn)) PublishServed();
        }
    }

    /// <summary>The server options: name, instructions, the tool list and the call handler.</summary>
    public McpServerOptions CreateOptions() => CreateOptions(new StrongBox<string?>());

    // seen: where this connection notes the tool list it last answered.
    private McpServerOptions CreateOptions(StrongBox<string?> seen) => new()
    {
        ServerInfo = new Implementation { Name = "DotCharter", Version = Version() },
        ServerInstructions = Instructions,
        Capabilities = new ServerCapabilities { Tools = new ToolsCapability { ListChanged = true } },
        Handlers = new McpServerHandlers
        {
            ListToolsHandler = (request, _) => ValueTask.FromResult(new ListToolsResult { Tools = [.. ListFor(seen).Select(t => t.Tool)] }),
            CallToolHandler = (request, _) => CallAsync(request.Params, request.Server.ClientInfo?.Name)
        }
    };

    /// <summary>
    /// A server for one client on <paramref name="transport" />; the caller runs it (<c>RunAsync</c>) and disposes it.
    /// <paramref name="clientNamed" /> runs each time the server learns a new name or version for its client.
    /// </summary>
    public McpServer Create(ITransport transport, ILoggerFactory? loggerFactory = null, Action? clientNamed = null)
    {
        var seen = new StrongBox<string?>();
        var options = CreateOptions(seen);
        if (clientNamed is not null) options.Filters.Message.IncomingFilters.Add(ClientInfoWatch(clientNamed));
        var server = McpServer.Create(transport, options, loggerFactory);
        _listSeen.AddOrUpdate(server, seen);
        return server;
    }

    /// <summary>
    /// Calls <paramref name="clientNamed" /> once a message has made the client's name known. Older clients send it
    /// in <c>initialize</c>; newer protocol versions skip that handshake and send it with every request instead,
    /// so the server's <c>ClientInfo</c> is read after each incoming message, not on one notification.
    /// </summary>
    private static McpMessageFilter ClientInfoWatch(Action clientNamed)
    {
        Implementation? seen = null;
        return next => async (context, token) =>
        {
            await next(context, token).ConfigureAwait(false);
            var now = context.Server.ClientInfo;
            if (now is null || (seen is not null && seen.Name == now.Name && seen.Version == now.Version)) return;
            seen = now;
            clientNamed();
        };
    }

    /// <summary>Runs one tool call and logs its name, sizes and duration (never the chart's contents).</summary>
    private async ValueTask<CallToolResult> CallAsync(CallToolRequestParams? request, string? clientName)
    {
        var clock = Stopwatch.StartNew();
        var result = await RunAsync(request, clientName);
        _logger?.Info(AppLogCategory.Mcp,
            $"Tool '{request?.Name}' from '{clientName ?? UnnamedClient}': request {Encoding.UTF8.GetByteCount(McpJson.ArgumentsText(request?.Arguments))} B, " +
            $"result {Encoding.UTF8.GetByteCount(result.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text ?? "")} B, " +
            $"{clock.ElapsedMilliseconds} ms{(result.IsError == true ? ", error" : "")}.");
        return result;
    }

    private async ValueTask<CallToolResult> RunAsync(CallToolRequestParams? request, string? clientName)
    {
        var entry = Volatile.Read(ref _served).FirstOrDefault(t => string.Equals(t.Tool.Name, request?.Name, StringComparison.Ordinal));
        if (entry is null) return Error($"there is no tool named \"{request?.Name}\"; {McpJson.ReloadHint}");
        var arguments = McpJson.ArgumentsText(request!.Arguments);
        if (Encoding.UTF8.GetByteCount(arguments) > MaxRequestBytes)
            return Error($"the request is larger than {MaxRequestBytes / 1024} KB; send a smaller span");

        var source = string.IsNullOrWhiteSpace(clientName) ? UnnamedClient : clientName.Trim();
        try
        {
            var cursor = entry.Pages ? McpJson.TakeString(ref arguments, CursorField) : null;
            var id = entry.Tool.Annotations?.ReadOnlyHint == false ? McpJson.TakeString(ref arguments, RequestIdField) : null;
            if (id is null) return await RunToolAsync(entry, arguments, cursor, source);
            return await _requests.RunOnceAsync(source, id, entry.Tool.Name, arguments, () => RunToolAsync(entry, arguments, cursor, source));
        }
        catch (McpToolException e)
        {
            return Error(e.Message);
        }
    }

    // A read with no paging of its own is cut by McpResultPager; whatever still passes the cap is refused.
    private async Task<CallToolResult> RunToolAsync(McpToolEntry entry, string arguments, string? cursor, string source)
    {
        try
        {
            string? scratch;
            (entry, arguments, cursor, scratch) = Route(entry, arguments, cursor, source);
            var run = entry.Run(arguments, source);
            var answer = entry.Timed ? await WithReadTimeout(run) : await run;
            var text = McpJson.Text(answer is McpImageAnswer images ? images.Body : answer);
            if (entry.Pages) text = McpResultPager.Fit(text, cursor);
            text = McpScratchTools.MarkCursor(text, scratch);
            if (Encoding.UTF8.GetByteCount(text) > McpPaging.MaxResultBytes)
                return Error($"the result would be larger than {McpPaging.MaxResultBytes / 1024} KB; ask for a smaller range");
            return new CallToolResult { Content = [new TextContentBlock { Text = text }, .. ImageBlocks(answer)] };
        }
        catch (McpToolException e)
        {
            return Error(e.Message);
        }
    }

    // The read itself is left to finish (or not) on the UI thread; only the client stops waiting for it.
    private async Task<object> WithReadTimeout(Task<object> run)
    {
        try
        {
            return await run.WaitAsync(ReadTimeout);
        }
        catch (TimeoutException)
        {
            _logger?.Warning(AppLogCategory.Mcp, $"A read did not finish within {ReadTimeout.TotalSeconds:0.#} s; the UI thread is busy.");
            throw new McpToolException($"DotCharter did not answer within {ReadTimeout.TotalSeconds:0.#} seconds: the app is busy " +
                "(a long command, a save or an open dialog). Nothing was changed. Call ping to see when it is idle, then read again.");
        }
    }

    private static CallToolResult Error(string message) =>
        new() { IsError = true, Content = [new TextContentBlock { Text = message }] };

    private static IEnumerable<ContentBlock> ImageBlocks(object answer) => answer is McpImageAnswer images
        ? images.Pngs.Select(png => (ContentBlock)ImageContentBlock.FromBytes(png, "image/png"))
        : [];

    // The chart reads list the optional scratch argument in their schema.
    private static McpToolEntry WithScratchArgument(McpToolEntry entry)
    {
        if (McpScratchTools.IsScratchRead(entry.Tool.Name)) entry.Tool.InputSchema = McpScratchTools.WithScratchArgument(entry.Tool.InputSchema);
        return entry;
    }

    // Every read the server pages lists cursor, every change call requestId (the instructions say what each does).
    private static McpToolEntry WithCallFields(McpToolEntry entry)
    {
        if (entry.Pages) entry.Tool.InputSchema = McpJson.WithStringField(entry.Tool.InputSchema, CursorField);
        if (entry.Tool.Annotations?.ReadOnlyHint == false) entry.Tool.InputSchema = McpJson.WithStringField(entry.Tool.InputSchema, RequestIdField);
        return entry;
    }

    // A chart read with a scratch id runs the scratch's own copy of the tool, without the id. Its cursors, the server's
    // and the tool's own, page only the chart they came from (McpScratchTools.ChartCursor).
    private (McpToolEntry Entry, string Arguments, string? Cursor, string? Scratch) Route(McpToolEntry entry, string arguments, string? cursor, string source)
    {
        if (!McpScratchTools.IsScratchRead(entry.Tool.Name)) return (entry, arguments, cursor, null);
        var id = McpScratchTools.TakeScratchId(arguments, out var rest);
        (rest, cursor) = (McpScratchTools.WithChartCursor(rest, id), McpScratchTools.ChartCursor(cursor, id));
        if (id is null) return (entry, rest, cursor, null);
        var tools = _scratchTools.GetValue(_scratch.Require(source, id), ScratchTools);
        return (tools.First(t => t.Tool.Name == entry.Tool.Name), rest, cursor, id);
    }

    private List<McpToolEntry> ScratchTools(ChartScratch scratch)
    {
        var chart = new McpScratchChart(scratch, _chart);
        var tempo = new McpTempoTools(_ui, chart, null);
        return [.. Tools(chart, new McpProposalTools(_proposals, _ui, chart, _deps.Reporter, tempo: tempo), tempo).Where(t => McpScratchTools.IsScratchRead(t.Tool.Name))];
    }

    // The served list, noted as the one this client has now seen.
    private IReadOnlyList<McpToolEntry> ListFor(StrongBox<string?> seen)
    {
        var served = Volatile.Read(ref _served);
        seen.Value = Fingerprint(served);
        return served;
    }

    // Called under the add-on lock: the new list, then a notification to each client that saw a different one.
    private void PublishServed()
    {
        IReadOnlyList<McpToolEntry> served = [.. _tools, .. _addOns.OrderBy(a => a.Key, StringComparer.Ordinal).SelectMany(a => a.Value)];
        Volatile.Write(ref _served, served);
        var now = Fingerprint(served);
        foreach (var (server, seen) in _listSeen)
        {
            if (seen.Value is { } last && last != now) _ = AnnounceAsync(server);
        }
    }

    private async Task AnnounceAsync(McpServer server)
    {
        try
        {
            await server.SendNotificationAsync(NotificationMethods.ToolListChangedNotification);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
        {
            _logger?.Info(AppLogCategory.Mcp, "A client left before it heard that the tool list changed.");
        }
    }

    private static string Fingerprint(IReadOnlyList<McpToolEntry> tools) =>
        string.Join('\n', tools.Select(t => t.Tool.Name + '\t' + t.Tool.Description + '\t' + t.Tool.InputSchema.GetRawText()));

    private static McpToolEntry AddOnEntry(McpAddOnTool tool) => new(
        new Tool
        {
            Name = tool.Name,
            Description = tool.Description,
            InputSchema = tool.InputSchema,
            Annotations = new ToolAnnotations { ReadOnlyHint = tool.ReadOnly, DestructiveHint = false, OpenWorldHint = false }
        },
        async (arguments, _) =>
        {
            using var args = JsonDocument.Parse(arguments);
            return await tool.Run(args.RootElement.Clone());
        }, tool.ReadOnly);

    private static string Version() =>
        typeof(DotCharterMcpServer).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0";

}
