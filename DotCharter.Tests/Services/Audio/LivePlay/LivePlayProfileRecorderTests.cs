using DotCharter.Services.Audio.LivePlay;

namespace DotCharter.Tests.Services.Audio.LivePlay;

/// <summary>
///     The practice-profile half of a Live Play run: the store keys (path first,
///     then the library identity, then "untitled"), the load that takes them and
///     the record that writes under them, skipping a run where nothing was judged.
/// </summary>
public sealed class LivePlayProfileRecorderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dc-profile-recorder-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Theory]
    [InlineData("C:/songs/a.dcproj", "lib:abc", "C:/songs/a.dcproj")]
    [InlineData("", "lib:abc", "lib:abc")]
    [InlineData(null, null, "untitled")]
    public void TheSongKey_PrefersThePath_ThenTheIdentity(string? path, string? identity, string expected) =>
        Assert.Equal(expected, LivePlayProfileRecorder.SongKeyFor(path, identity));

    [Fact]
    public void TheArrangementKey_IsTypeAndName()
    {
        var arrangement = new Arrangement { Name = "Lead" };

        Assert.Equal($"{arrangement.ArrangementType}:Lead", LivePlayProfileRecorder.ArrangementKeyFor(arrangement));
    }

    [Fact]
    public void ARecordedRun_LandsUnderTheLoadedKeys()
    {
        var (recorder, store, state) = NewRecorder();
        state.CurrentSongIdentity = "lib:song";
        var arrangement = new Arrangement { Name = "Rhythm" };

        recorder.Load(arrangement, default);
        var profile = recorder.Record(Result(hits: 8, misses: 2), null, [], [], null, failed: false, default);

        Assert.Equal("lib:song", recorder.SongKey);
        Assert.Equal(LivePlayProfileRecorder.ArrangementKeyFor(arrangement), recorder.ArrangementKey);
        Assert.NotNull(profile);
        Assert.Single(store.GetProfile("lib:song", recorder.ArrangementKey).Sessions);
    }

    [Fact]
    public void ARunWithNothingJudged_IsNotRecorded()
    {
        var (recorder, store, state) = NewRecorder();
        state.CurrentSongIdentity = "lib:song";
        recorder.Load(new Arrangement { Name = "Lead" }, default);

        Assert.Null(recorder.Record(Result(hits: 0, misses: 0), null, [], [], null, failed: false, default));
        Assert.Empty(store.GetProfile("lib:song", recorder.ArrangementKey).Sessions);
    }

    [Fact]
    public void BeforeALoad_NothingIsRecorded()
    {
        var (recorder, _, _) = NewRecorder();

        Assert.Null(recorder.Record(Result(hits: 3, misses: 1), null, [], [], null, failed: false, default));
    }

    [Theory]
    [InlineData("Song", "Band", "Band - Song")]
    [InlineData("Song", "Unknown Artist", "Song")]
    [InlineData("  ", "Band", null)]
    public void TheDisplayName_IsArtistDashTitle(string title, string artist, string? expected)
    {
        var (recorder, _, state) = NewRecorder();
        var project = new ChartProject();
        project.Chart.SongName = title;
        project.Chart.Artist = artist;
        state.ActiveProject = project;

        Assert.Equal(expected, recorder.SongDisplayName());
    }

    private (LivePlayProfileRecorder Recorder, PracticeProfileService Store, ProjectState State) NewRecorder()
    {
        Directory.CreateDirectory(_dir);
        var store = new PracticeProfileService(logger: null, filePath: Path.Combine(_dir, "practice.json"));
        var state = new ProjectState();
        return (new LivePlayProfileRecorder(store, state), store, state);
    }

    private static LivePlaySessionResult Result(int hits, int misses) =>
        new(1000, hits / (double)Math.Max(1, hits + misses), hits, misses, hits + misses, hits, 30, 100, 1);
}
