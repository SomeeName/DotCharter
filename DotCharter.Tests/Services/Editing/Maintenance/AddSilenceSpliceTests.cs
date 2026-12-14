using System.Globalization;
using DotCharter.Presentation;
using DotCharter.Services.Editing;
using DotCharter.Services.Import.Audio;
using DotCharter.Tests.Services.Import.Audio;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Services.Editing.Maintenance;

/// <summary>
///     #313, the owner's option A: Add silence writes padded copies of the song and its stems, and the
///     project switches to them in ONE undo step. At the start the chart moves with the music; at the
///     end nothing moves. Undo points the project back at the untouched originals and reloads them.
/// </summary>
public sealed class AddSilenceSpliceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DotCharterTests", "addsilence-" + Guid.NewGuid().ToString("N"));
    private readonly FakeLocalization _text = FakeLocalization.English();

    public AddSilenceSpliceTests() => Directory.CreateDirectory(Path.Combine(_dir, "stems"));

    public void Dispose() => BestEffortDelete.Directory(_dir);

    /// <summary>A saved project in <see cref="_dir" /> with a WAVE song, one stem, a bookmark and a note.</summary>
    private ChartPowerToolsTests.Harness SavedProject(IAudioSilenceSplicer? splicer = null)
    {
        var h = new ChartPowerToolsTests.Harness(splicer: splicer ?? new AudioSilenceSplicer(null, null, null, () => null));
        var wav = WavSilencePadderTests.Wav(100, 1, 16, [.. Enumerable.Range(0, 200).Select(i => (byte)(i + 1))]);
        File.WriteAllBytes(Path.Combine(_dir, "song.wav"), wav);
        File.WriteAllBytes(Path.Combine(_dir, "stems", "drums.wav"), wav);
        var project = h.State.ActiveProject!;
        project.AudioFileName = "song.wav";
        project.Stems.Add(new Stem { Name = "drums", Path = Path.Combine("stems", "drums.wav") });
        project.Bookmarks.Add(new Bookmark { Time = 1500 });
        project.Annotations.Add(new ChartAnnotation { TimeMs = 2500 });
        h.State.CurrentProjectPath = Path.Combine(_dir, "project.rscp");
        h.State.CurrentAudioFileName = "song.wav";
        return h;
    }

    private static string Amount(double seconds) => seconds.ToString("0.###", CultureInfo.CurrentCulture);

    [Fact]
    public async Task Audio_splice_and_undo_redo_commit_song_replacement_revisions()
    {
        var h = SavedProject();
        var revision = h.State.SongAudioRevision;
        await h.Maintenance.AddSilenceAtEndAsync(1);
        Assert.Equal(++revision, h.State.SongAudioRevision);
        h.History.Undo();
        Assert.Equal(++revision, h.State.SongAudioRevision);
        h.History.Redo();
        Assert.Equal(++revision, h.State.SongAudioRevision);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FretScaleAndSilence_KeepTheOriginalBendAcrossUndoRedo(bool atStart)
    {
        var h = SavedProject();
        var project = h.State.ActiveProject!;
        var level = h.State.ActiveLevel!;
        level.Notes.Clear();
        var note = new GuitarNote
        {
            Position = new FractionalPosition(1), Sustain = new FractionalPosition(4), Fret = 5
        };
        var bend = new BendValue(new FractionalPosition(3), 1);
        note.BendValues.Add(bend);
        level.Notes.Add(note);
        var initial = ChartProjectCloner.Clone(project);
        h.History.Do(new MutateNotesAction(level.Notes, [note], n => n.Fret = 7));
        var afterFret = ChartProjectCloner.Clone(project);
        h.History.Do(Assert.IsType<BeatScaleAction>(new BeatScaleService(new FakeAppLogger())
            .BuildScaleAction(project, project.Beats[0].Time, project.Beats[^1].Time, 2)));
        Assert.Equal(new FractionalPosition(6), bend.Position);

        if (atStart) await h.Maintenance.AddSilenceAtBeginningAsync(1);
        else await h.Maintenance.AddSilenceAtEndAsync(1);
        var padded = ChartProjectCloner.Clone(project);
        for (var cycle = 0; cycle < 2; cycle++)
        {
            h.History.Undo();
            h.History.Undo();
            Assert.Equal(new FractionalPosition(3), note.BendValues[0].Position);
            Assert.Same(bend, note.BendValues[0]);
            AssertChart(afterFret, project);
            h.History.Redo();
            h.History.Redo();
            Assert.Same(bend, note.BendValues[0]);
            AssertChart(padded, project);
        }

        h.History.Undo();
        h.History.Undo();
        h.History.Undo();
        Assert.Same(bend, note.BendValues[0]);
        AssertChart(initial, project);
    }

    private static void AssertChart(ChartProject expected, ChartProject actual)
    {
        var differences = DeepCompare.Diff("project", expected, actual, new HashSet<string>());
        Assert.True(differences.Count == 0, string.Join("\n", differences));
    }

    [Fact]
    public async Task At_the_start_the_song_and_stems_are_padded_and_the_chart_moves_with_the_music()
    {
        var h = SavedProject();
        var project = h.State.ActiveProject!;
        var beats = project.Beats.Select(b => b.Time).ToList();
        var notes = project.Arrangements[0].Levels[0].Notes.Select(n => n.Position).ToList();

        var result = await h.Maintenance.AddSilenceAtBeginningAsync(2);

        Assert.Equal(beats.Select(t => t + 2000), project.Beats.Select(b => b.Time));
        Assert.Equal(notes, project.Arrangements[0].Levels[0].Notes.Select(n => n.Position));
        Assert.Equal(3500, project.Bookmarks[0].Time);
        Assert.Equal(4500, project.Annotations[0].TimeMs);
        Assert.Equal(2000, project.Chart.MainAudioOffsetAdded);
        Assert.Equal("song-silence1.wav", project.AudioFileName);
        Assert.Equal("song-silence1.wav", h.State.CurrentAudioFileName);
        Assert.Equal(Path.Combine("stems", "silence-1", "drums.wav"), project.Stems[0].Path);
        Assert.True(File.Exists(Path.Combine(_dir, "stems", "silence-1", "drums.wav")));
        Assert.Equal([Path.Combine(_dir, "song-silence1.wav")], h.Session.LoadedAudio);
        Assert.Equal(_text.Format("Status_SilenceAddedAtStart", Amount(2)), CommandResultText.Format(result, _text));
    }

    [Fact]
    public async Task One_undo_puts_back_the_original_audio_stems_and_grid_and_redo_reapplies_them()
    {
        var h = SavedProject();
        var project = h.State.ActiveProject!;
        var beats = project.Beats.Select(b => b.Time).ToList();

        await h.Maintenance.AddSilenceAtBeginningAsync(1.5);
        h.History.Undo();

        Assert.Equal(beats, project.Beats.Select(b => b.Time));
        Assert.Equal(1500, project.Bookmarks[0].Time);
        Assert.Equal(0, project.Chart.MainAudioOffsetAdded);
        Assert.Equal("song.wav", project.AudioFileName);
        Assert.Equal("song.wav", h.State.CurrentAudioFileName);
        Assert.Equal(Path.Combine("stems", "drums.wav"), project.Stems[0].Path);
        Assert.Equal(Path.Combine(_dir, "song.wav"), h.Session.LoadedAudio[^1]);
        Assert.False(h.History.CanUndo);

        h.History.Redo();

        Assert.Equal(beats.Select(t => t + 1500), project.Beats.Select(b => b.Time));
        Assert.Equal("song-silence1.wav", h.State.CurrentAudioFileName);
        Assert.Equal(Path.Combine(_dir, "song-silence1.wav"), h.Session.LoadedAudio[^1]);
    }

    [Fact]
    public async Task At_the_end_the_audio_is_padded_and_nothing_moves()
    {
        var h = SavedProject();
        var project = h.State.ActiveProject!;
        var beats = project.Beats.Select(b => b.Time).ToList();

        var result = await h.Maintenance.AddSilenceAtEndAsync(3);

        Assert.Equal(beats, project.Beats.Select(b => b.Time));
        Assert.Equal(1500, project.Bookmarks[0].Time);
        Assert.Equal(0, project.Chart.MainAudioOffsetAdded);
        Assert.Equal("song-silence1.wav", project.AudioFileName);
        Assert.Equal(Path.Combine("stems", "silence-1", "drums.wav"), project.Stems[0].Path);
        Assert.True(h.History.CanUndo);
        Assert.Equal(_text.Format("Status_SilenceAddedAtEnd", Amount(3)), CommandResultText.Format(result, _text));
    }

    [Fact]
    public async Task Adding_silence_returns_a_done_result_and_writes_nothing_to_the_status_line_itself()
    {
        var h = SavedProject();

        var result = await h.Maintenance.AddSilenceAtBeginningAsync(2);

        Assert.Equal(CommandOutcome.Done, result.Outcome);
        Assert.Equal("Status_SilenceAddedAtStart", result.Key);
        Assert.Equal([Amount(2)], result.Args);
        Assert.True(result.Succeeded);
        // Only the "writing the padded files" progress went out through the report event; the outcome is the caller's to show.
        Assert.NotEqual(CommandResultText.Format(result, _text), h.State.MainDisplayMessage);
    }

    [Fact]
    public async Task A_refused_silence_returns_why_as_a_result()
    {
        var h = SavedProject();
        h.State.CurrentAudioFileName = Path.Combine(_dir, "song.wav");
        h.State.CurrentProjectPath = "";

        var result = await h.Maintenance.AddSilenceAtEndAsync(2);

        Assert.Equal(CommandOutcome.NothingToDo, result.Outcome);
        Assert.Equal("Status_AddSilenceNeedsSavedProject", result.Key);
        Assert.Equal(StatusSeverity.Warning, result.Severity);
        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Silence_with_no_chart_open_or_a_zero_length_is_a_result_too()
    {
        var h = SavedProject();

        Assert.Equal("Status_TempoMapOperationNoChange", (await h.Maintenance.AddSilenceAtEndAsync(0)).Key);
        h.State.ActiveProject = null;
        Assert.Equal("Status_NoChartLoaded", (await h.Maintenance.AddSilenceAtEndAsync(2)).Key);
    }

    [Fact]
    public async Task An_unsaved_session_has_nowhere_to_write_and_changes_nothing()
    {
        var h = SavedProject();
        h.State.CurrentAudioFileName = Path.Combine(_dir, "song.wav");
        h.State.CurrentProjectPath = "";
        var beats = h.State.ActiveProject!.Beats.Select(b => b.Time).ToList();

        var result = await h.Maintenance.AddSilenceAtBeginningAsync(2);

        Assert.Equal(_text["Status_AddSilenceNeedsSavedProject"], CommandResultText.Format(result, _text));
        Assert.Equal(beats, h.State.ActiveProject!.Beats.Select(b => b.Time));
        Assert.False(h.History.CanUndo);
        Assert.False(File.Exists(Path.Combine(_dir, "song-silence1.wav")));
    }

    [Fact]
    public async Task Missing_audio_is_reported_before_anything_is_written()
    {
        var h = SavedProject();
        h.State.CurrentAudioFileName = "";

        var result = await h.Maintenance.AddSilenceAtBeginningAsync(2);

        Assert.Equal(_text["Status_ProjectAudioMissing"], CommandResultText.Format(result, _text));
        Assert.False(h.History.CanUndo);
    }

    [Fact]
    public async Task A_failed_splice_says_why_and_records_no_step()
    {
        File.WriteAllBytes(Path.Combine(_dir, "song.mp3"), [1, 2, 3]);
        var h = SavedProject();
        h.State.ActiveProject!.AudioFileName = "song.mp3";
        h.State.CurrentAudioFileName = "song.mp3";
        var beats = h.State.ActiveProject.Beats.Select(b => b.Time).ToList();

        var result = await h.Maintenance.AddSilenceAtBeginningAsync(2);

        Assert.Equal(_text["Status_AddSilenceFailed_NoFfmpeg"], CommandResultText.Format(result, _text));
        Assert.Equal(CommandOutcome.Failed, result.Outcome);
        Assert.Equal(StatusSeverity.Error, result.Severity);
        Assert.Equal(beats, h.State.ActiveProject.Beats.Select(b => b.Time));
        Assert.Equal("song.mp3", h.State.CurrentAudioFileName);
        Assert.False(h.History.CanUndo);
        Assert.Empty(h.Session.LoadedAudio);
    }

    // Stems separated while one side of the step was playing must line up with the audio the
    // other side plays. The song is 100 frames a second, so a second of silence is 100 frames.

    /// <summary>What a separation leaves: one stem made from the audio playing now, replacing the set.</summary>
    private void Separate(ChartPowerToolsTests.Harness h, string name = "vocals")
    {
        var audio = Path.Combine(_dir, h.State.CurrentAudioFileName!);
        File.Copy(audio, Path.Combine(_dir, "stems", name + ".wav"), overwrite: true);
        var stems = h.State.ActiveProject!.Stems;
        stems.Clear();
        stems.Add(new Stem { Name = name, Path = Path.Combine("stems", name + ".wav"), Volume = 0.5 });
    }

    private static byte[] Samples(string path)
    {
        var bytes = File.ReadAllBytes(path);
        using var stream = new MemoryStream(bytes);
        var layout = WavSilencePadder.ReadLayout(stream)!;
        return bytes.AsSpan((int)layout.DataOffset, (int)layout.DataLength).ToArray();
    }

    /// <summary>Every stem the project lists has the samples (so the start and the length) of the audio it plays.</summary>
    private void AssertStemsMatchTheAudio(ChartPowerToolsTests.Harness h)
    {
        var audio = Samples(Path.Combine(_dir, h.State.CurrentAudioFileName!));
        var stems = h.State.ActiveProject!.Stems;
        Assert.NotEmpty(stems);
        foreach (var stem in stems)
        {
            Assert.False(stem.Muted);
            Assert.Equal(audio, Samples(Path.Combine(_dir, stem.Path)));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stems_separated_on_the_padded_audio_line_up_after_undo_and_redo(bool atStart)
    {
        var h = SavedProject();
        h.State.ActiveProject!.Stems.Clear();
        if (atStart) await h.Maintenance.AddSilenceAtBeginningAsync(1);
        else await h.Maintenance.AddSilenceAtEndAsync(1);
        Separate(h);

        h.History.Undo();
        await h.Maintenance.SilenceAudioSettled;

        Assert.Equal("song.wav", h.State.CurrentAudioFileName);
        Assert.Equal(Path.Combine(_dir, "song.wav"), h.Session.LoadedAudio[^1]);
        AssertStemsMatchTheAudio(h);
        var trimmed = h.State.ActiveProject!.Stems[0];
        Assert.Equal(("vocals", 0.5), (trimmed.Name, trimmed.Volume));
        Assert.True(File.Exists(Path.Combine(_dir, "stems", "vocals.wav")), "the separated stems are never deleted");

        h.History.Redo();
        await h.Maintenance.SilenceAudioSettled;

        Assert.Equal("song-silence1.wav", h.State.CurrentAudioFileName);
        AssertStemsMatchTheAudio(h);
        Assert.Equal(Path.Combine("stems", "vocals.wav"), h.State.ActiveProject!.Stems[0].Path);

        h.History.Undo();
        await h.Maintenance.SilenceAudioSettled;
        Assert.Equal(trimmed.Path, h.State.ActiveProject!.Stems[0].Path);
        Assert.False(Directory.Exists(Path.Combine(_dir, "stems", "aligned-2")), "a second undo reuses the first files");
    }

    [Fact]
    public async Task Stems_separated_on_the_original_audio_are_padded_on_redo()
    {
        var h = SavedProject();
        await h.Maintenance.AddSilenceAtBeginningAsync(1);
        h.History.Undo();
        await h.Maintenance.SilenceAudioSettled;
        Separate(h);

        h.History.Redo();
        await h.Maintenance.SilenceAudioSettled;

        Assert.Equal("song-silence1.wav", h.State.CurrentAudioFileName);
        AssertStemsMatchTheAudio(h);
        Assert.Equal(Path.Combine("stems", "aligned-1", "vocals.wav"), h.State.ActiveProject!.Stems[0].Path);
    }

    [Fact]
    public async Task Stems_padded_with_the_audio_are_switched_by_the_snapshot_alone()
    {
        var h = SavedProject();
        await h.Maintenance.AddSilenceAtEndAsync(1);

        h.History.Undo();
        await h.Maintenance.SilenceAudioSettled;
        Assert.Equal(Path.Combine("stems", "drums.wav"), h.State.ActiveProject!.Stems[0].Path);
        AssertStemsMatchTheAudio(h);

        h.History.Redo();
        await h.Maintenance.SilenceAudioSettled;
        Assert.Equal(Path.Combine("stems", "silence-1", "drums.wav"), h.State.ActiveProject!.Stems[0].Path);
        AssertStemsMatchTheAudio(h);
        Assert.False(Directory.Exists(Path.Combine(_dir, "stems", "aligned-1")));
    }

    [Fact]
    public async Task A_stem_that_cannot_be_lined_up_is_muted_and_named()
    {
        var h = SavedProject();
        h.State.ActiveProject!.Stems.Clear();
        await h.Maintenance.AddSilenceAtBeginningAsync(1);
        File.WriteAllBytes(Path.Combine(_dir, "stems", "bass.mp3"), [1, 2, 3]);
        h.State.ActiveProject!.Stems.Add(new Stem { Name = "bass", Path = Path.Combine("stems", "bass.mp3") });

        h.History.Undo();
        await h.Maintenance.SilenceAudioSettled;

        var stem = Assert.Single(h.State.ActiveProject!.Stems);
        Assert.True(stem.Muted);
        Assert.Equal(_text.Format("Status_AddSilenceStemsNotAligned", "bass"), h.State.MainDisplayMessage);
        Assert.Equal("song.wav", h.State.CurrentAudioFileName);
    }
}
