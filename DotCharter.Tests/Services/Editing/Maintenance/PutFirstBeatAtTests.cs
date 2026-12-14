using System.Globalization;
using DotCharter.Presentation;
using DotCharter.Services.Editing;
using DotCharter.Services.Import.Audio;
using DotCharter.Tests.Services.Import.Audio;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Services.Editing.Maintenance;

/// <summary>
///     #1456, Tempo map ▸ Start &amp; end ▸ Put the first beat at: the first downbeat lands exactly
///     on the target by padding, by cutting silence the app added, or (when a cut would reach the
///     music) by padding a little and adding whole measures. Every timed item keeps its place in
///     the music, and the whole thing is one undo step.
/// </summary>
public sealed class PutFirstBeatAtTests : IDisposable
{
    private const int SongFrames = 100; // 1 s at 100 Hz, mono, 16-bit
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DotCharterTests", "firstbeat-" + Guid.NewGuid().ToString("N"));
    private readonly FakeLocalization _text = FakeLocalization.English();

    public PutFirstBeatAtTests() => Directory.CreateDirectory(Path.Combine(_dir, "stems"));

    public void Dispose() => BestEffortDelete.Directory(_dir);

    /// <summary>A saved project whose first beat sits at <paramref name="firstBeatMs" />, with a WAVE song,
    /// one stem, a bookmark and an annotation; <paramref name="addedMs" /> of its start is silence the app added.</summary>
    private ChartPowerToolsTests.Harness SavedProject(double firstBeatMs, double addedMs = 0)
    {
        var h = new ChartPowerToolsTests.Harness(splicer: new AudioSilenceSplicer(null, null, null, () => null));
        var wav = WavSilencePadderTests.Wav(100, 1, 16, [.. Enumerable.Range(0, SongFrames * 2).Select(i => (byte)(i + 1))]);
        File.WriteAllBytes(Path.Combine(_dir, "song.wav"), wav);
        File.WriteAllBytes(Path.Combine(_dir, "stems", "drums.wav"), wav);
        var project = h.State.ActiveProject!;
        foreach (var beat in project.Beats) beat.Time += firstBeatMs;
        project.Chart.MainAudioOffsetAdded = addedMs;
        project.AudioFileName = "song.wav";
        project.Stems.Add(new Stem { Name = "drums", Path = Path.Combine("stems", "drums.wav") });
        project.Bookmarks.Add(new Bookmark { Time = firstBeatMs + 1500 });
        project.Annotations.Add(new ChartAnnotation { TimeMs = firstBeatMs + 2500 });
        h.State.CurrentProjectPath = Path.Combine(_dir, "project.rscp");
        h.State.CurrentAudioFileName = "song.wav";
        return h;
    }

    /// <summary>Where each note, bookmark and annotation sits in the song, in ms.</summary>
    private static List<double> Timeline(ChartProject project) =>
    [
        .. project.Arrangements[0].Levels[0].Notes.Select(n => project.Beats[n.Position.BeatId].Time),
        .. project.Bookmarks.Select(b => b.Time),
        .. project.Annotations.Select(a => a.TimeMs)
    ];

    private static long SongFramesIn(string path)
    {
        using var stream = File.OpenRead(path);
        return WavSilencePadder.ReadLayout(stream)!.DataLength / 2;
    }

    private static string S(double seconds) => seconds.ToString("0.###", CultureInfo.CurrentCulture);

    [Fact]
    public async Task A_first_beat_before_the_target_gets_silence_padded_and_everything_moves_with_the_music()
    {
        var h = SavedProject(800);
        var project = h.State.ActiveProject!;
        var timeline = Timeline(project);
        var positions = project.Arrangements[0].Levels[0].Notes.Select(n => n.Position).ToList();

        var result = await h.Maintenance.PutFirstBeatAtAsync(1.0);

        Assert.Equal(1000, project.Beats[0].Time);
        Assert.Equal(timeline.Select(t => t + 200), Timeline(project));
        Assert.Equal(positions, project.Arrangements[0].Levels[0].Notes.Select(n => n.Position));
        Assert.Equal(200, project.Chart.MainAudioOffsetAdded, 6);
        Assert.Equal(SongFrames + 20, SongFramesIn(Path.Combine(_dir, project.AudioFileName)));
        Assert.Equal(SongFrames + 20, SongFramesIn(Path.Combine(_dir, project.Stems[0].Path)));
        Assert.Equal(_text.Format("Status_FirstBeatPadded", S(0.2), S(1)), CommandResultText.Format(result, _text));
        Assert.Equal(CommandOutcome.Done, result.Outcome);
    }

    [Fact]
    public async Task A_first_beat_after_the_target_has_the_added_silence_cut_and_everything_moves_with_the_music()
    {
        var h = SavedProject(800, addedMs: 800);
        var project = h.State.ActiveProject!;
        var timeline = Timeline(project);

        var result = await h.Maintenance.PutFirstBeatAtAsync(0.5);

        Assert.Equal(500, project.Beats[0].Time);
        Assert.Equal(timeline.Select(t => t - 300), Timeline(project));
        Assert.Equal(500, project.Chart.MainAudioOffsetAdded, 6);
        Assert.Equal(SongFrames - 30, SongFramesIn(Path.Combine(_dir, project.AudioFileName)));
        Assert.Equal(SongFrames - 30, SongFramesIn(Path.Combine(_dir, project.Stems[0].Path)));
        Assert.Equal(_text.Format("Status_FirstBeatTrimmed", S(0.3), S(0.5)), CommandResultText.Format(result, _text));
    }

    [Fact]
    public async Task A_cut_that_would_reach_the_music_pads_and_adds_whole_measures_instead()
    {
        // Nothing at the start is known silence, so 300 ms cannot be cut: one 2 s measure and 1.7 s of padding.
        var h = SavedProject(800);
        var project = h.State.ActiveProject!;
        var timeline = Timeline(project);
        var beatCount = project.Beats.Count;
        var positions = project.Arrangements[0].Levels[0].Notes.Select(n => n.Position).ToList();

        var result = await h.Maintenance.PutFirstBeatAtAsync(0.5);

        Assert.Equal(500, project.Beats[0].Time);
        Assert.True(project.Beats[0].IsMeasure);
        Assert.Equal(beatCount + 4, project.Beats.Count);
        Assert.Equal(positions.Select(p => p + 4),
            project.Arrangements[0].Levels[0].Notes.Select(n => n.Position));
        Assert.Equal(timeline.Select(t => t + 1700), Timeline(project));
        Assert.Equal(SongFrames + 170, SongFramesIn(Path.Combine(_dir, project.AudioFileName)));
        Assert.Equal(_text.Plural("Status_FirstBeatMeasuresAddedOne", "Status_FirstBeatMeasuresAdded", 1, S(1.7), S(0.5)),
            CommandResultText.Format(result, _text));
    }

    [Theory]
    [InlineData(1.0, 0)]
    [InlineData(0.5, 800)]
    [InlineData(0.5, 0)]
    public async Task One_undo_puts_back_the_audio_and_every_time_and_redo_reapplies_it(double target, double addedMs)
    {
        var h = SavedProject(800, addedMs);
        var project = h.State.ActiveProject!;
        var original = ChartProjectCloner.Clone(project);

        await h.Maintenance.PutFirstBeatAtAsync(target);
        var moved = ChartProjectCloner.Clone(project);
        Assert.Single(h.History.GetUndoSteps());

        h.History.Undo();
        AssertChart(original, project);
        Assert.Equal("song.wav", h.State.CurrentAudioFileName);
        Assert.False(h.History.CanUndo);

        h.History.Redo();
        AssertChart(moved, project);
        Assert.Equal(target * 1000, project.Beats[0].Time);
    }

    [Fact]
    public async Task A_first_beat_already_on_the_target_changes_nothing()
    {
        var h = SavedProject(800);

        var result = await h.Maintenance.PutFirstBeatAtAsync(0.8);

        Assert.Equal(_text.Format("Status_FirstBeatAlreadyAt", S(0.8)), CommandResultText.Format(result, _text));
        Assert.Equal(CommandOutcome.NothingToDo, result.Outcome);
        Assert.False(h.History.CanUndo);
        Assert.False(File.Exists(Path.Combine(_dir, "song-silence1.wav")));
    }

    [Fact]
    public async Task A_locked_beat_map_gets_no_measures_added()
    {
        var h = SavedProject(800);
        h.State.ActiveProject!.IsBeatMapLocked = true;

        var result = await h.Maintenance.PutFirstBeatAtAsync(0.5);

        Assert.Equal(_text["Status_BeatMapLocked"], CommandResultText.Format(result, _text));
        Assert.Equal(800, h.State.ActiveProject.Beats[0].Time);
        Assert.False(h.History.CanUndo);
    }

    private static void AssertChart(ChartProject expected, ChartProject actual)
    {
        var differences = DeepCompare.Diff("project", expected, actual, new HashSet<string>());
        Assert.True(differences.Count == 0, string.Join("\n", differences));
    }
}
