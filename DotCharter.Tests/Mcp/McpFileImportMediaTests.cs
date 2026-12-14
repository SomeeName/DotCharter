using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Export.GuitarPro;
using DotCharter.Services.Package.DcSong;
using DotCharter.Tests.Presentation.Dialogs;
using DotCharter.Tests.Services.Editing.ExternalPaste;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Over a real MCP client (#1295), the rest of the File menu: the Guitar Pro and MIDI imports are held steps that change
///     nothing while they wait and apply as one undo step; attach audio, audio from YouTube and stem separation are held and
///     run the app's own command (a fake here) only when the charter applies them, taking only the file or URL named in the
///     call and never making stems over stems; the .dcsong export writes into the project's export folder only. Each test
///     works in a temp project folder it creates and deletes; nothing touches the network.
/// </summary>
[Collection("AlphaTab")]
public sealed class McpFileImportMediaTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dc-mcp-import-" + Guid.NewGuid().ToString("N"));

    public McpFileImportMediaTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public async Task Guitar_pro_import_is_held_then_adds_arrangements_as_one_undo_step()
    {
        var f = new ChartProposalFixture();
        File.WriteAllBytes(Path.Combine(_dir, "tab.gp"), GpExporter.ExportToBytes(f.Arrangement, f.Level, f.Project.Beats, "Tab", "Band"));
        await using var rig = await McpTestRig.StartAsync(f);
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");
        var revision = await Revision(rig);
        var before = f.Snapshot();
        var count = f.Project.Arrangements.Count;

        var unknown = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "importGuitarPro", path = "tab.gp", tracks = new[] { 99 } }));
        var held = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "importGuitarPro", path = "tab.gp" }));

        Assert.Equal(ChartProposalRejectionCodes.Malformed, unknown.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal(before, f.Snapshot());
        Assert.Equal(count, f.Project.Arrangements.Count);

        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(held.GetProperty("id").GetString()!, f.Project, f.History));
        Assert.Single(f.History.GetUndoSteps());
        Assert.True(f.Project.Arrangements.Count > count);
        Assert.Contains(f.Project.Arrangements.Skip(count), a => a.Levels.Any(l => l.Notes.Count + l.Chords.Count > 0));
        f.History.Undo();
        Assert.Equal(count, f.Project.Arrangements.Count);
        Assert.Equal(before, f.Snapshot());
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task Guitar_pro_import_stores_a_copy_with_the_project_unless_keepTab_is_false(bool? keepTab, bool stored)
    {
        var f = new ChartProposalFixture();
        File.WriteAllBytes(Path.Combine(_dir, "tab.gp"), GpExporter.ExportToBytes(f.Arrangement, f.Level, f.Project.Beats, "Tab", "Band"));
        await using var rig = await McpTestRig.StartAsync(f);
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");
        var revision = await Revision(rig);
        var count = f.Project.Arrangements.Count;
        object step = keepTab is { } k ? new { op = "importGuitarPro", path = "tab.gp", keepTab = k } : new { op = "importGuitarPro", path = "tab.gp" };

        var held = await rig.ReadAsync("propose_steps", Steps(revision, step));
        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        // Nothing is copied while the proposal waits.
        Assert.False(Directory.Exists(Path.Combine(_dir, ".dotcharter", "tabs")));
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(held.GetProperty("id").GetString()!, f.Project, f.History));

        Assert.Equal(stored, f.Project.StoredTabs.Count == 1 && Directory.GetFiles(Path.Combine(_dir, ".dotcharter", "tabs"), "*", SearchOption.AllDirectories).Length == 1);
        Assert.Equal(stored, f.Project.TabLinks.Count == f.Project.Arrangements.Count - count && f.Project.TabLinks.Count > 0);
        f.History.Undo();
        Assert.Empty(f.Project.TabLinks);
    }

    [Fact]
    public async Task Midi_import_is_held_then_adds_a_draft_arrangement_as_one_undo_step()
    {
        var f = new ChartProposalFixture();
        File.WriteAllBytes(Path.Combine(_dir, "riff.mid"),
            new SyntheticMidiClip().WithConductor(4, 4, 120).Note(64, 0, 480).Note(67, 480, 480).Build());
        File.WriteAllBytes(Path.Combine(_dir, "empty.mid"), new SyntheticMidiClip().WithConductor(4, 4, 120).Build());
        await using var rig = await McpTestRig.StartAsync(f);
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");
        var revision = await Revision(rig);
        var count = f.Project.Arrangements.Count;

        var empty = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "importMidi", path = "empty.mid" }));
        var held = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "importMidi", path = "riff.mid", name = "Riff" }));

        Assert.Equal(ChartProposalRejectionCodes.NoChange, empty.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal(count, f.Project.Arrangements.Count);

        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(held.GetProperty("id").GetString()!, f.Project, f.History));
        Assert.Single(f.History.GetUndoSteps());
        var draft = Assert.Single(f.Project.Arrangements.Skip(count));
        Assert.Equal("Riff", draft.Name);
        Assert.Equal(2, draft.Levels.Single().Notes.Count);
        f.History.Undo();
        Assert.Equal(count, f.Project.Arrangements.Count);
    }

    [Fact]
    public async Task Attach_audio_runs_only_on_apply_with_the_file_named_and_only_alone()
    {
        var f = new ChartProposalFixture();
        var media = new FakeMedia();
        await using var rig = await McpTestRig.StartAsync(f, media: media);
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");
        File.WriteAllBytes(Path.Combine(_dir, "take.wav"), [1, 2, 3]);
        var revision = await Revision(rig);

        var (missing, missingError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "attachAudio", path = "nope.wav" }));
        object[] both = [new { op = "attachAudio", path = "take.wav" }, new { op = "lockBeatMap", locked = true }];
        var mixed = await rig.ReadAsync("propose_steps", new { projectRevision = revision, steps = both });
        var held = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "attachAudio", path = "take.wav" }));
        var id = held.GetProperty("id").GetString()!;

        Assert.True(missingError, missing);
        Assert.Equal(ChartProposalRejectionCodes.StepFailed, mixed.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Empty(media.Calls);
        Assert.Throws<InvalidOperationException>(() => f.Host.Apply(id, f.Project, f.History));
        Assert.Equal(ChartProposalApplyResult.MediaFailed, await f.Host.ApplyAsync(id, f.Project, f.History, Padding()));

        Assert.Equal(ChartProposalApplyResult.Applied, await f.Host.ApplyAsync(id, f.Project, f.History, Padding(), media));
        Assert.Equal(["attach " + Path.Combine(_dir, "take.wav")], media.Calls);
        Assert.Empty(f.History.GetUndoSteps());
        Assert.Equal(ChartProposalApplyResult.NotHeld, await f.Host.ApplyAsync(id, f.Project, f.History, Padding(), media));
        Assert.Single(media.Calls);
    }

    [Fact]
    public async Task Youtube_audio_takes_only_the_url_in_the_call_and_runs_on_apply()
    {
        var f = new ChartProposalFixture();
        var media = new FakeMedia();
        await using var rig = await McpTestRig.StartAsync(f, media: media);
        var revision = await Revision(rig);
        const string url = "https://www.youtube.com/watch?v=abcdefghijk";

        var (refused, refusedError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "attachYoutubeAudio", url = "https://example.com/a" }));
        var (noUrl, noUrlError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "attachYoutubeAudio" }));
        var held = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "attachYoutubeAudio", url }));

        Assert.True(refusedError, refused);
        Assert.Contains("not a YouTube video URL", refused, StringComparison.Ordinal);
        Assert.True(noUrlError, noUrl);
        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Empty(media.Calls);
        Assert.Equal(ChartProposalApplyResult.Applied,
            await f.Host.ApplyAsync(held.GetProperty("id").GetString()!, f.Project, f.History, Padding(), media));
        Assert.Equal(["youtube " + url], media.Calls);
    }

    [Fact]
    public async Task Separate_stems_is_held_and_checked_again_on_apply_so_it_never_makes_stems_over_stems()
    {
        var f = new ChartProposalFixture();
        var media = new FakeMedia();
        await using var rig = await McpTestRig.StartAsync(f, media: media);
        var revision = await Revision(rig);

        var proposal = await rig.ReadAsync("separate_stems", new { projectRevision = revision });
        var later = await rig.ReadAsync("separate_stems", new { projectRevision = revision });

        Assert.True(proposal.GetProperty("status").GetString() == "held", proposal.ToString());
        Assert.Empty(media.Calls);
        Assert.Equal(ChartProposalApplyResult.Applied,
            await f.Host.ApplyAsync(proposal.GetProperty("id").GetString()!, f.Project, f.History, Padding(), media));
        Assert.Equal(["stems"], media.Calls);

        // An archive turned up while the second proposal waited: applying it runs nothing.
        media.Refusal = "a stem archive already exists for this song";
        Assert.Equal(ChartProposalApplyResult.MediaFailed,
            await f.Host.ApplyAsync(later.GetProperty("id").GetString()!, f.Project, f.History, Padding(), media));
        var (again, againError) = await rig.CallAsync("separate_stems", new { projectRevision = revision });
        Assert.True(againError, again);
        Assert.Contains("stem archive already exists", again, StringComparison.Ordinal);
        Assert.Single(media.Calls);
    }

    [Fact]
    public async Task Dcsong_export_writes_only_into_the_export_folder_from_a_copy()
    {
        var f = new ChartProposalFixture();
        f.Project.Chart.SongName = "Tune";
        f.Project.Chart.Artist = "Band";
        var dcSong = new FakeDcSong();
        await using var rig = await McpTestRig.StartAsync(f, dcSong: dcSong);
        rig.Chart.AudioFile = "song.ogg";
        var (noFile, noFileError) = await rig.CallAsync("export_dcsong");
        Assert.True(noFileError, noFile);
        Assert.Contains("no file yet", noFile, StringComparison.Ordinal);

        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");
        var before = f.Snapshot();
        var done = await rig.ReadAsync("export_dcsong", new { lossless = true });

        var expected = Path.Combine(_dir, "export", "Band - Tune" + DcSongFormat.Extension);
        Assert.Equal("exported", done.GetProperty("status").GetString());
        Assert.Equal(expected, done.GetProperty("path").GetString());
        var request = Assert.Single(dcSong.Requests);
        Assert.Equal(expected, request.OutputPath);
        Assert.True(request.Lossless);
        Assert.NotSame(f.Project, request.Project);
        Assert.Equal("song.ogg", dcSong.ProbedAudio);
        Assert.Equal(before, f.Snapshot());
        Assert.Empty(f.History.GetUndoSteps());
    }

    private static async Task<long> Revision(McpTestRig rig) => (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();

    private static IProjectSilencePadding Padding() => RecordingProxy.Create<IProjectSilencePadding>().Proxy;

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };

    /// <summary>The app's audio commands, recorded: nothing is attached, downloaded or separated.</summary>
    private sealed class FakeMedia : IProjectMediaCommands
    {
        public List<string> Calls { get; } = [];
        public string? Refusal { get; set; }

        public string? YoutubeRefusal(string url) => url.Contains("youtube.com", StringComparison.Ordinal) ? null : "that is not a YouTube video URL";

        public string? StemsRefusal() => Refusal;

        public Task<bool> AttachAudioAsync(string filePath) => Record("attach " + filePath);

        public Task<bool> AttachYoutubeAudioAsync(string url) => Record("youtube " + url);

        public Task<bool> SeparateStemsAsync() => Record("stems");

        private Task<bool> Record(string call)
        {
            Calls.Add(call);
            return Task.FromResult(true);
        }
    }

    /// <summary>The .dcsong writer, recorded: ffmpeg is "there" and the package is a placeholder file.</summary>
    private sealed class FakeDcSong : IDcSongExporter
    {
        public List<DcSongWriteRequest> Requests { get; } = [];
        public string? ProbedAudio { get; private set; }

        public Task<DcSongExportProbe> ProbeAsync(DcSongProbeRequest request, CancellationToken cancellationToken = default)
        {
            ProbedAudio = request.AudioPath;
            return Task.FromResult(new DcSongExportProbe(true, true, 10, []) { AudioPath = Path.Combine(request.ProjectDirectory, request.AudioPath) });
        }

        public Task<DcSongWriteResult> WriteAsync(DcSongWriteRequest request, IProgress<DcSongWriteProgress>? progress, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            File.WriteAllBytes(request.OutputPath, [1]);
            return Task.FromResult(new DcSongWriteResult(request.OutputPath, null!, 1, []));
        }
    }
}
