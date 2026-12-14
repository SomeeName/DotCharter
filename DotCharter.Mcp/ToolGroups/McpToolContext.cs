using DotCharter.Core.Linking;
using DotCharter.Mcp.Tools;
using DotCharter.Services.Ai.Match;
using DotCharter.Services.Audio.Features;
using DotCharter.Services.Editing.Catalog;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;
using DotCharter.Services.Export;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Services.Package.DcSong;
using DotCharter.Tone.Audio.Tonelab;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.ToolGroups;

/// <summary>What the tool groups are built from besides the chart: the app's services, any of them missing in tests.</summary>
internal sealed record McpToolDeps(ChartQualityReporter Reporter, Func<MeasureContentOptions> LinkRule, IRocksmithProjectExporter? Exporter, IMcpMixer? Mixer,
    McpTempoSources? TempoSources, IPhraseCatalogService? Riffs, IDcSongExporter? DcSong, IOfflineRigHost? OfflineRig,
    Func<AppConfig>? Config = null, IMcpChartImages? Images = null, Func<IGameToneRenderer?>? GameTone = null, Func<IGameToneSession?>? GameSession = null)
{
    /// <summary>The audio features read so far, one store for the whole server so a song is decoded once.</summary>
    public AudioFeatureStore AudioFeatures { get; } = new();

    /// <summary>The stems' pitch tracks read so far, one store for the whole server so every stem check reads a stem once.</summary>
    public StemPitchTrackStore StemPitchTracks { get; } = new();
}

/// <summary>
///     What one tool group builds its tools over: <see cref="Chart" /> is the chart they read, the live one or a scratch's
///     copy; <see cref="LiveChart" /> is always the live one. The proposal, tempo, scratch and findings tools are shared by
///     every group built over the same chart.
/// </summary>
internal sealed record McpToolContext(IUiDispatcher Ui, IMcpOpenChart Chart, IMcpOpenChart LiveChart, ChartProposalHost Proposals, McpToolDeps Deps,
    McpProposalTools Propose, McpTempoTools Tempo, McpScratchTools Scratch, Func<TimeSpan> PingWait)
{
    public McpFindingsTool Findings { get; } = new(Deps.Reporter, Ui, Chart, Proposals.Operations.Naming);

    // get_project keeps a copy of the live project at the revision it answers, for get_changes; a scratch's does not.
    public object KeepRevision(object answer)
    {
        if (ReferenceEquals(Chart, LiveChart) && Chart.Project is { } project) Proposals.Revisions.Record(project);
        return answer;
    }
}
