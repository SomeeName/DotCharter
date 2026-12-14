using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Export;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Over a real MCP client (#1260): <c>get_song_metadata</c> and <c>get_audio_check_spots</c> show the state, the
///     <c>generateShowlights</c>, <c>setAudioCheckSpots</c> and <c>setSongMetadata</c> steps of <c>propose_steps</c> are
///     held or refused, write nothing while they wait and apply as one undo step; <c>export_rocksmith</c> runs the export
///     and is refused with no chart open or no project file.
/// </summary>
public sealed class McpMetadataStepToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task Metadata_showlight_and_audio_check_steps_are_held_or_refused_and_the_read_tools_show_the_result()
    {
        var f = new ChartProposalFixture();
        f.Project.Chart.SongName = "Title";
        f.Project.Chart.Artist = "Artist";
        f.Arrangement.AudioCheckSpots = [new AudioCheckSpot(ChartProposalFixture.At(9), AudioCheckReason.TempoFromTab)];
        await using var rig = await McpTestRig.StartAsync(f);
        rig.Chart.AudioLengthMs = 16000;
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var before = f.Snapshot();

        var meta = await rig.ReadAsync("get_song_metadata");
        Assert.Equal("Title", meta.GetProperty("title").GetString());
        Assert.Equal(0, meta.GetProperty("showlights").GetInt32());
        var spots = await rig.ReadAsync("get_audio_check_spots", Lead);
        Assert.Equal(["3.2"], spots.GetProperty("spots").EnumerateArray().Select(s => s.GetProperty("at").GetString()));

        var held = await rig.ReadAsync("propose_steps", new
        {
            projectRevision = revision,
            steps = new object[]
            {
                new { op = "setSongMetadata", title = "Renamed", year = "2001", previewStart = "0:05" },
                new { op = "generateShowlights" },
                new { op = "setAudioCheckSpots", arrangement = Lead, mark = "all" }
            }
        });
        var badYear = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "setSongMetadata", year = "01" }));
        var late = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "setSongMetadata", previewStart = "1:00" }));
        var (mixed, mixedError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "generateShowlights", title = "x" }));
        var (noMark, noMarkError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "setAudioCheckSpots", arrangement = Lead }));

        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal(ChartProposalRejectionCodes.Malformed, badYear.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.Equal(ChartProposalRejectionCodes.OutsideSong, late.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(mixedError, mixed);
        Assert.Contains("takes only", mixed, StringComparison.Ordinal);
        Assert.True(noMarkError, noMark);
        Assert.Contains("mark", noMark, StringComparison.Ordinal);
        Assert.Equal(before, f.Snapshot());
        Assert.Equal("Title", f.Project.Chart.SongName);

        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(held.GetProperty("id").GetString()!, f.Project, f.History));
        Assert.Single(f.History.GetUndoSteps());
        var after = await rig.ReadAsync("get_song_metadata");
        Assert.Equal("Renamed", after.GetProperty("title").GetString());
        Assert.Equal("0:05.000", after.GetProperty("previewStart").GetString());
        Assert.True(after.GetProperty("showlights").GetInt32() > 0);
        Assert.Empty((await rig.ReadAsync("get_audio_check_spots", Lead)).GetProperty("spots").EnumerateArray());

        f.History.Undo();
        Assert.Equal(before, f.Snapshot());
        Assert.Equal("Title", (await rig.ReadAsync("get_song_metadata")).GetProperty("title").GetString());
        Assert.Single((await rig.ReadAsync("get_audio_check_spots", Lead)).GetProperty("spots").EnumerateArray());
    }

    [Fact]
    public async Task Export_runs_the_export_against_the_project_file_and_reports_its_path_and_warnings()
    {
        var f = new ChartProposalFixture();
        var exporter = new RecordingExporter();
        await using var rig = await McpTestRig.StartAsync(f, exporter);
        var (noFile, noFileError) = await rig.CallAsync("export_rocksmith");
        Assert.True(noFileError, noFile);
        Assert.Contains("no file yet", noFile, StringComparison.Ordinal);

        var dir = Path.Combine(Path.GetTempPath(), "dc-mcp-export-" + Guid.NewGuid().ToString("N"));
        try
        {
            rig.Chart.ProjectPath = Path.Combine(dir, "song.dcproj");
            rig.Chart.AudioLengthMs = 12345;
            var done = await rig.ReadAsync("export_rocksmith");
            Assert.Equal("exported", done.GetProperty("status").GetString());
            Assert.Equal(Path.Combine(dir, "export", "song_p.psarc"), done.GetProperty("path").GetString());
            Assert.Equal(["a warning"], done.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()));
            Assert.Equal(rig.Chart.ProjectPath, exporter.Path);
            Assert.Equal(12345, exporter.AudioLengthMs);
            Assert.NotSame(f.Project, exporter.Snapshot);

            exporter.Refusal = "2 blocking export error(s)";
            var (refused, refusedError) = await rig.CallAsync("export_rocksmith");
            Assert.True(refusedError, refused);
            Assert.Contains("nothing was exported: 2 blocking", refused, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Export_is_refused_when_no_chart_is_open()
    {
        await using var rig = await McpTestRig.StartAsync(new ChartProposalFixture(), new RecordingExporter());
        rig.Chart.Project = null;
        var (text, isError) = await rig.CallAsync("export_rocksmith");
        Assert.True(isError, text);
        Assert.Contains("no chart is open", text, StringComparison.Ordinal);
    }

    // The audio runs past the beat map and the closing fog sits after both (D130, no D12). Two measures added at
    // the end, then the fog moved into the new last bar: the step after addMeasures names the new bar, and the check
    // judges the closing fog at the audio's end, not at the new last beat. Applied, neither D12 nor D130 is left.
    [Fact]
    public async Task Measures_added_at_the_end_cover_a_closing_fog_and_a_later_step_names_the_new_bars()
    {
        var f = new ChartProposalFixture();
        f.Project.Beats.RemoveAt(f.Project.Beats.Count - 1);
        f.Project.Showlights.Add(new Showlight { Type = "FOG_GREEN", Position = ChartProposalFixture.At(0) });
        f.Project.Showlights.Add(new Showlight { Type = "BEAMS_OFF", Position = ChartProposalFixture.At(0) });
        f.Project.Showlights.Add(new Showlight { Type = "FOG_BLUE", Position = TimelineMath.PositionFromMs(16400, f.Project.Beats) });
        await using var rig = await McpTestRig.StartAsync(f);
        rig.Chart.AudioLengthMs = 16200;
        Assert.Equal(["D130"], ShowlightCodes(f, 16200));
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();

        var held = await rig.ReadAsync("propose_steps", new
        {
            projectRevision = revision,
            steps = new object[] { new { op = "addMeasures", count = 2, atStart = false }, new { op = "moveShowlight", showlight = 2, at = "10.1" } }
        });

        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(held.GetProperty("id").GetString()!, f.Project, f.History));
        Assert.Equal(10, f.Project.Beats.Count(b => b.IsMeasure));
        Assert.Equal(18000, f.Project.Showlights[2].GetTimeMs(f.Project.Beats), 3);
        Assert.Empty(ShowlightCodes(f, 16200));
    }

    private static List<string> ShowlightCodes(ChartProposalFixture f, double audioLengthMs) =>
    [
        .. new ArrangementValidationService(new FakeAppLogger()).Validate(f.Arrangement, f.Project.Beats, audioLengthMs, f.Project)
            .Select(i => i.Code).Where(c => c is "D12" or "D130")
    ];

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };

    private sealed class RecordingExporter : IRocksmithProjectExporter
    {
        public string? Refusal { get; set; }
        public string? Path { get; private set; }
        public double AudioLengthMs { get; private set; }
        public ChartProject? Snapshot { get; private set; }

        public Task<ProjectExportResult> ExportAsync(string projectPath, ChartProject snapshot, double audioLengthMs, CancellationToken cancellationToken)
        {
            Path = projectPath;
            AudioLengthMs = audioLengthMs;
            Snapshot = snapshot;
            return Task.FromResult(Refusal is null
                ? new ProjectExportResult(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(projectPath)!, "export", "song_p.psarc"), ["a warning"], null)
                : ProjectExportResult.Refused(Refusal));
        }
    }
}
