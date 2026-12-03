using System.Diagnostics;
using System.Reflection;
using System.Text;
using DotCharter.Mcp.Tools;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;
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

    internal const string Instructions =
        "DotCharter is a guitar and bass chart editor. These tools read the chart that is open in it and propose edits. " +
        "Read first (get_project, then get_beats, get_structure, get_sounds and the others), then propose. " +
        "A proposal is never written into the chart by you: DotCharter checks it with its own rules and holds it, and the " +
        "charter accepts or rejects it in the app. A rejected proposal comes back with {code, reason, at} rows to act on. " +
        "Positions are quoted back exactly as read, in the grid spelling 'measure.beat' or 'measure.beat+n/d'. " +
        "Every proposal quotes the arrangement's revision, or the tone's for a tone; after an edit, read again. " +
        "For tones read get_tones, get_tone and get_gear_catalog first: gear, knobs and ranges must come from that catalogue.";

    private readonly IAppLogger? _logger;
    private readonly IReadOnlyList<ToolEntry> _tools;

    public DotCharterMcpServer(IUiDispatcher ui, IMcpOpenChart chart, ChartProposalHost proposals, ChartQualityReporter reporter,
        IAppLogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(chart);
        ArgumentNullException.ThrowIfNull(proposals);
        ArgumentNullException.ThrowIfNull(reporter);
        _logger = logger;
        var propose = new McpProposalTools(proposals, ui, chart, logger);
        var findings = new McpFindingsTool(reporter, ui, chart);
        _tools =
        [
            Read<NoArgs>("get_project", "The open chart: title, artist, length, and its arrangements (index, name, type, strings, tuning, capo, levels, revision).",
                (_, _) => ui.InvokeAsync(() => McpChartReader.Project(chart))),
            Read<BeatsArgs>("get_beats", "The beat grid of a measure range: start time, time signature, tempo and beat times per measure.",
                (a, _) => ui.InvokeAsync(() => McpChartReader.Beats(chart, a))),
            Read<StructureArgs>("get_structure", "Sections and phrases: name, start, end and iteration.",
                (a, _) => ui.InvokeAsync(() => McpChartReader.Structure(chart, a))),
            Read<RangeArgs>("get_sounds", $"Notes and chords in a range on one level (at most {McpPaging.MaxSounds} per page): string, fret, sustain, techniques; a chord's template, frets, fingers and name.",
                (a, _) => ui.InvokeAsync(() => McpChartReader.Sounds(chart, a))),
            Read<TemplateArgs>("get_chord_templates", "Chord templates: id, frets, fingers, name, display name, arpeggio flag and how many chords use each.",
                (a, _) => ui.InvokeAsync(() => McpChartReader.ChordTemplates(chart, a))),
            Read<RangeArgs>("get_anchors", "FHP (fret hand position) anchors in a range: position, fret and width.",
                (a, _) => ui.InvokeAsync(() => McpChartReader.Anchors(chart, a))),
            Read<RangeArgs>("get_hand_shapes", "Hand shapes in a range: span, template id and arpeggio flag.",
                (a, _) => ui.InvokeAsync(() => McpChartReader.HandShapes(chart, a))),
            Read<FindingArgs>("get_findings", $"The quality report's findings for an arrangement (at most {McpPaging.MaxFindings} per page): code, severity, message, time, and whether auto-fix can repair it.",
                (a, _) => findings.ReadAsync(a)),
            Read<TonesArgs>("get_tones", "The project's Rocksmith tones: key, name, revision, volume, descriptors, amp and how many places use each; also the keys the chart uses with no tone behind them.",
                (a, _) => ui.InvokeAsync(() => McpToneReader.Tones(chart, a))),
            Read<ToneArgs>("get_tone", "One tone in full: volume, descriptors, the gear and knob values per slot, and where the chart uses it.",
                (a, _) => ui.InvokeAsync(() => McpToneReader.Tone(chart, a))),
            Read<GearCatalogArgs>("get_gear_catalog", "The gear a tone may use, by type: key, name, category, and each knob's key, unit, range and default. The first page also lists the slots, the volume range and the descriptors.",
                (a, _) => ui.InvokeAsync(() => McpToneReader.GearCatalog(chart, a))),
            Read<StructureArgs>("get_tone_slots", "Which tones an arrangement uses: its base, slots A to D, and its tone changes.",
                (a, _) => ui.InvokeAsync(() => McpToneReader.Slots(chart, a))),
            Read<NoArgs>("list_proposals", "Your proposals and where each stands: held, applied, rejected, stale or withdrawn. A held one with outOfDate (the reason) cannot be applied as the chart is now; an undo can make it current again.",
                (_, source) => propose.ListAsync(source)),
            Write<ProposeAnchorsArgs>("propose_anchors", "Propose FHP anchors for [start, end): they replace the anchors there, the first at start. Quote every note and chord in the span as read.",
                (a, source) => propose.AnchorsAsync(source, a)),
            Write<ProposeFingeringArgs>("propose_fingering", "Propose fingers (one per string, -1 for none) for listed chords, quoting each chord's position and frets.",
                (a, source) => propose.FingeringAsync(source, a)),
            Write<ProposeChordNamesArgs>("propose_chord_names", "Propose a name for each listed chord's shape, quoting its position and frets.",
                (a, source) => propose.ChordNamesAsync(source, a)),
            Write<ProposeStructureArgs>("propose_structure", "Propose sections and phrases to add, rename, move or remove on the beat grid, quoting each touched marker's position and name.",
                (a, source) => propose.StructureAsync(source, a)),
            Write<ProposeToneArgs>("propose_tone", "Propose a new tone: key, name, volume, one to three descriptors, and its gear by slot (Amp and Cabinet are required). Knobs you leave out are at their default.",
                (a, source) => propose.ToneAsync(source, a)),
            Write<ProposeToneEditArgs>("propose_tone_edit", "Propose changes to a tone, quoting its revision. Send only what changes, down to one knob; everything else stays. Other gear in a slot starts at its default knobs.",
                (a, source) => propose.ToneEditAsync(source, a)),
            Write<ProposeToneRenameArgs>("propose_tone_rename", "Propose a new key for a tone, quoting its revision. Every place that uses the tone follows.",
                (a, source) => propose.ToneRenameAsync(source, a)),
            Write<ProposeToneDeleteArgs>("propose_tone_delete", "Propose to delete a tone that nothing uses, quoting its revision.",
                (a, source) => propose.ToneDeleteAsync(source, a)),
            Write<ProposeToneSlotsArgs>("propose_tone_slots", "Propose which tones an arrangement's base and slots A to D hold, quoting the arrangement's revision. A slot you leave out stays; an empty text clears it.",
                (a, source) => propose.ToneSlotsAsync(source, a)),
            Write<WithdrawArgs>("withdraw_proposal", "Take back one of your proposals that is still waiting for review.",
                (a, source) => Task.FromResult(propose.Withdraw(source, a)))
        ];
    }

    /// <summary>The tool names, in the order the tool list shows them.</summary>
    public IReadOnlyList<string> ToolNames => [.. _tools.Select(t => t.Tool.Name)];

    /// <summary>The server options: name, instructions, the tool list and the call handler.</summary>
    public McpServerOptions CreateOptions() => new()
    {
        ServerInfo = new Implementation { Name = "DotCharter", Version = Version() },
        ServerInstructions = Instructions,
        Capabilities = new ServerCapabilities { Tools = new ToolsCapability() },
        Handlers = new McpServerHandlers
        {
            ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult { Tools = [.. _tools.Select(t => t.Tool)] }),
            CallToolHandler = (request, _) => CallAsync(request.Params, request.Server.ClientInfo?.Name)
        }
    };

    /// <summary>
    /// A server for one client on <paramref name="transport" />; the caller runs it (<c>RunAsync</c>) and disposes it.
    /// <paramref name="clientNamed" /> runs each time the server learns a new name or version for its client.
    /// </summary>
    public McpServer Create(ITransport transport, ILoggerFactory? loggerFactory = null, Action? clientNamed = null)
    {
        var options = CreateOptions();
        if (clientNamed is not null) options.Filters.Message.IncomingFilters.Add(ClientInfoWatch(clientNamed));
        return McpServer.Create(transport, options, loggerFactory);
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
        var entry = _tools.FirstOrDefault(t => string.Equals(t.Tool.Name, request?.Name, StringComparison.Ordinal));
        if (entry is null) return Error($"there is no tool named \"{request?.Name}\"");
        var arguments = McpJson.ArgumentsText(request!.Arguments);
        if (Encoding.UTF8.GetByteCount(arguments) > MaxRequestBytes)
            return Error($"the request is larger than {MaxRequestBytes / 1024} KB; send a smaller span");

        var source = string.IsNullOrWhiteSpace(clientName) ? UnnamedClient : clientName.Trim();
        try
        {
            var text = McpJson.Text(await entry.Run(arguments, source));
            if (Encoding.UTF8.GetByteCount(text) > McpPaging.MaxResultBytes)
                return Error($"the result would be larger than {McpPaging.MaxResultBytes / 1024} KB; ask for a smaller range");
            return new CallToolResult { Content = [new TextContentBlock { Text = text }] };
        }
        catch (McpToolException e)
        {
            return Error(e.Message);
        }
    }

    private static CallToolResult Error(string message) =>
        new() { IsError = true, Content = [new TextContentBlock { Text = message }] };

    private static ToolEntry Read<T>(string name, string description, Func<T, string, Task<object>> run) =>
        Entry(name, description, true, run);

    private static ToolEntry Write<T>(string name, string description, Func<T, string, Task<object>> run) =>
        Entry(name, description, false, run);

    private static ToolEntry Entry<T>(string name, string description, bool readOnly, Func<T, string, Task<object>> run) => new(
        new Tool
        {
            Name = name,
            Description = description,
            InputSchema = McpJson.SchemaOf<T>(),
            Annotations = new ToolAnnotations { ReadOnlyHint = readOnly, DestructiveHint = false, OpenWorldHint = false }
        },
        (arguments, source) => run(McpJson.Decode<T>(arguments), source));

    private static string Version() =>
        typeof(DotCharterMcpServer).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0";

    private sealed record ToolEntry(Tool Tool, Func<string, string, Task<object>> Run);
}
