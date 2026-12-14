using DotCharter.Mcp.Tools;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Tempo.Estimate;
using DotCharter.Services.Editing.Tempo.RecordingAlignment;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1290 over a real MCP client: the tempo map's read tools (<c>get_beat_grid_alignment</c>, <c>estimate_bpm</c>,
///     <c>get_recording_alignment</c>) answer from the dialogs' services, and the five tempo steps are listed by
///     <c>list_operations</c> with their fields and refusals, read from <c>propose_steps</c> and held or refused, writing
///     nothing (chart or settings) while they wait.
/// </summary>
public sealed class McpTempoToolsTests
{
    private sealed class FakeEstimator : ITempoEstimateService
    {
        public List<(string? Path, double? Start, double? End)> Calls { get; } = [];

        public Task<TempoEstimateOutcome> EstimateAsync(string? audioPath, double? startMs, double? endMs, CancellationToken cancellationToken)
        {
            Calls.Add((audioPath, startMs, endMs));
            return Task.FromResult(new TempoEstimateOutcome(TempoEstimate.From(100, startMs ?? 0, 40), TempoEstimateFailure.None));
        }
    }

    private sealed class FakeAlignment : IRecordingAlignmentService
    {
        public List<string?> Paths { get; } = [];

        public Task<RecordingAlignmentAnalysis> AnalyzeAsync(ChartProject project, RecordingAlignmentRange range, bool keepAnchors,
            string? audioPath, CancellationToken cancellationToken, string? projectPath = null)
        {
            Paths.Add(audioPath);
            return Task.FromResult(new RecordingAlignmentAnalysis(TempoToolStepProposalTests.Analysis(project, 12), RecordingAlignmentFailure.None));
        }

        public RecordingAlignmentApplyStatus Apply(ChartProject project, RecordingAlignmentProposal proposal, IReadOnlySet<int> acceptedSections) =>
            throw new InvalidOperationException("the MCP never applies");
    }

    [Fact]
    public async Task Tempo_steps_are_listed_with_their_fields_and_refusals()
    {
        await using var rig = await McpTestRig.StartAsync();
        var rows = (await rig.ReadListAsync("list_operations", "operations")).ToList();
        string[] Fields(string op) => [.. Row(op).GetProperty("fields").EnumerateArray().Select(f => f.GetString()!)];
        string[] Refusals(string op) => [.. Row(op).GetProperty("refusals").EnumerateArray().Select(f => f.GetString()!)];
        System.Text.Json.JsonElement Row(string op) => rows.Single(r => r.GetProperty("op").GetString() == op);

        Assert.Equal(["offsetMs"], Fields("alignBeatGrid"));
        Assert.Equal(["bpm", "fromMs"], Fields("applyBpmEstimate"));
        Assert.Equal(["alignment", "sections"], Fields("alignToRecording"));
        Assert.Equal(["locked"], Fields("lockBeatMap"));
        Assert.Equal(["seconds"], Fields("setDefaultStartSilence"));
        Assert.Contains(ChartProposalRejectionCodes.NoEstimate, Refusals("alignBeatGrid"));
        Assert.Contains(ChartProposalRejectionCodes.BeatMapLocked, Refusals("applyBpmEstimate"));
        Assert.Contains(ChartProposalRejectionCodes.AlignmentStale, Refusals("alignToRecording"));
        Assert.Contains(ChartProposalRejectionCodes.NoChange, Refusals("lockBeatMap"));
        Assert.Contains(ChartProposalRejectionCodes.SilenceRange, Refusals("setDefaultStartSilence"));
    }

    [Fact]
    public async Task Tempo_reads_answer_from_the_dialogs_services_and_their_steps_hold_without_writing()
    {
        var fixture = new ChartProposalFixture();
        TempoToolStepProposalTests.Prepare(fixture);
        foreach (var note in fixture.Level.Notes) note.Position = new FractionalPosition(note.Position.BeatId, new Fraction(1, 16));
        foreach (var chord in fixture.Level.Chords) chord.Position = new FractionalPosition(chord.Position.BeatId, new Fraction(1, 16));
        var estimator = new FakeEstimator();
        var alignment = new FakeAlignment();
        var settings = new FakeConfigurationService();
        settings.AppConfig.LeadingSilenceSeconds = 10;
        await using var rig = await McpTestRig.StartAsync(fixture, tempo: new McpTempoSources(estimator, alignment, () => "song.ogg", settings));
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var before = fixture.Snapshot();
        var beats = fixture.Project.Beats.Select(b => b.Time).ToList();

        var grid = await rig.ReadAsync("get_beat_grid_alignment");
        var bpm = await rig.ReadAsync("estimate_bpm", new { fromMs = 22000.0, toMs = 26000.0 });
        var analysis = await rig.ReadAsync("get_recording_alignment");
        var id = analysis.GetProperty("alignment").GetString();

        Assert.True(grid.GetProperty("suggested").GetBoolean(), grid.ToString());
        Assert.True(grid.GetProperty("offsetMs").GetDouble() > 0, grid.ToString());
        Assert.Equal(100, bpm.GetProperty("bpm").GetDouble());
        Assert.Equal(50, bpm.GetProperty("half").GetDouble());
        Assert.Equal("10.1", bpm.GetProperty("startsAt").GetString());
        Assert.Equal([("song.ogg", 22000.0, 26000.0)], estimator.Calls.Select(c => (c.Path, c.Start, c.End)));
        Assert.Equal(["song.ogg"], alignment.Paths);
        Assert.True(analysis.GetProperty("sections")[0].GetProperty("suggested").GetBoolean(), analysis.ToString());

        foreach (var step in new object[]
                 {
                     new { op = "alignBeatGrid" }, new { op = "applyBpmEstimate", bpm = 100.0, fromMs = 22000.0 },
                     new { op = "alignToRecording", alignment = id }, new { op = "lockBeatMap", locked = true },
                     new { op = "setDefaultStartSilence", seconds = 2.5 }
                 })
        {
            var held = await rig.ReadAsync("propose_steps", Steps(revision, step));
            Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        }

        var same = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "setDefaultStartSilence", seconds = 10.0 }));
        var (unknown, unknownError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "alignToRecording", alignment = "align-99" }));
        var (extra, extraError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "lockBeatMap", locked = true, bpm = 90.0 }));

        Assert.Equal(ChartProposalRejectionCodes.NoChange, same.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(unknownError, unknown);
        Assert.Contains("get_recording_alignment", unknown, StringComparison.Ordinal);
        Assert.True(extraError, extra);
        Assert.Contains("takes only", extra, StringComparison.Ordinal);
        Assert.Equal(before, fixture.Snapshot());
        Assert.Equal(beats, fixture.Project.Beats.Select(b => b.Time));
        Assert.False(fixture.Project.IsBeatMapLocked);
        Assert.Equal(10, settings.AppConfig.LeadingSilenceSeconds);
    }

    [Fact]
    public async Task Audio_reads_are_a_tool_error_without_the_apps_services()
    {
        await using var rig = await McpTestRig.StartAsync();
        var (text, isError) = await rig.CallAsync("estimate_bpm");
        var (alignText, alignError) = await rig.CallAsync("get_recording_alignment");

        Assert.True(isError, text);
        Assert.True(alignError, alignText);
        Assert.Contains("not available", text, StringComparison.Ordinal);
    }

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };
}
