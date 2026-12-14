using System.Xml.Linq;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Tests.Services.Import.Audio;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Services.Parsing.Rscp;

/// <summary>
///     The one-time shift of a chart timed against the old MP3 decode (#1503): a project saved
///     before <c>dcAudioTiming</c> whose song is a LAME MP3 moves 1,729 samples earlier on open,
///     once; everything else opens as it was saved.
/// </summary>
public sealed class Mp3PrimingMigrationTests : IDisposable
{
    private const double LameShiftMs = 1729 * 1000.0 / 44100;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DotCharterTests", "mp3-migration-" + Guid.NewGuid().ToString("N"));

    public Mp3PrimingMigrationTests() => Directory.CreateDirectory(_dir);

    private string ProjectPath => Path.Combine(_dir, "song.dcproj");

    [Fact]
    public void A_new_project_records_its_audio_timing_and_reopens_unshifted()
    {
        WriteLameMp3("song.mp3");
        new RscpChartSerializer().Save(ProjectPath, NewProject("song.mp3"));

        Assert.Equal("1", XDocument.Load(ProjectPath).Root!.Element("dcAudioTiming")?.Value);
        var reopened = new RscpChartSerializer().Load(ProjectPath);
        Assert.Equal(ChartProject.CurrentAudioTiming, reopened.AudioTiming);
        Assert.Equal(1000, reopened.Beats[0].Time, 9);
    }

    [Fact]
    public void An_old_mp3_project_moves_earlier_once_and_the_save_records_it()
    {
        WriteLameMp3("song.mp3");
        WriteLameMp3("bass.mp3");
        File.WriteAllBytes(Path.Combine(_dir, "drums.wav"), []);
        SaveAsOldProject(NewProject("song.mp3"));

        var opened = new RscpChartSerializer().Load(ProjectPath);

        Assert.Equal(ChartProject.CurrentAudioTiming, opened.AudioTiming);
        Assert.Equal(1000 - LameShiftMs, opened.Beats[0].Time, 6);
        Assert.Equal(1500 - LameShiftMs, opened.Beats[1].Time, 6);
        Assert.Equal(2000 - LameShiftMs, opened.Bookmarks[0].Time, 6);
        // A WAV stem made from the old decode keeps its place against the song; an MP3 stem
        // moved with its own priming, which is the song's.
        Assert.Equal(10 - LameShiftMs, opened.Stems.Single(s => s.Name == "drums").Offset, 6);
        Assert.Equal(10, opened.Stems.Single(s => s.Name == "bass").Offset, 6);

        new RscpChartSerializer().Save(ProjectPath, opened);
        var again = new RscpChartSerializer().Load(ProjectPath);
        Assert.Equal(1000 - LameShiftMs, again.Beats[0].Time, 6);
    }

    [Fact]
    public void An_old_project_on_a_wav_song_does_not_move()
    {
        File.WriteAllBytes(Path.Combine(_dir, "song.wav"), "RIFF\0\0\0\0WAVEfmt "u8.ToArray());
        SaveAsOldProject(NewProject("song.wav"));

        var opened = new RscpChartSerializer().Load(ProjectPath);

        Assert.Equal(ChartProject.CurrentAudioTiming, opened.AudioTiming);
        Assert.Equal(1000, opened.Beats[0].Time, 9);
    }

    [Fact]
    public void An_old_project_whose_song_is_missing_waits_for_the_song()
    {
        SaveAsOldProject(NewProject("song.mp3"));

        var opened = new RscpChartSerializer().Load(ProjectPath);

        Assert.Equal(0, opened.AudioTiming);
        Assert.Equal(1000, opened.Beats[0].Time, 9);
        new RscpChartSerializer().Save(ProjectPath, opened);
        WriteLameMp3("song.mp3");
        Assert.Equal(1000 - LameShiftMs, new RscpChartSerializer().Load(ProjectPath).Beats[0].Time, 6);
    }

    /// <summary>A Charter project was timed in Charter, never against this engine.</summary>
    [Fact]
    public void A_charter_project_is_not_shifted()
    {
        WriteLameMp3("song.mp3");
        var path = Path.Combine(_dir, "song.rscp");
        new RscpChartSerializer().Save(path, NewProject("song.mp3"));
        var doc = XDocument.Load(path);
        doc.Root!.Elements().Where(e => e.Name.LocalName.StartsWith("dc", StringComparison.Ordinal)).Remove();
        doc.Save(path);

        var opened = new RscpChartSerializer().Load(path);

        Assert.Equal(ChartProject.CurrentAudioTiming, opened.AudioTiming);
        Assert.Equal(1000, opened.Beats[0].Time, 9);
    }

    private void WriteLameMp3(string name) =>
        File.WriteAllBytes(Path.Combine(_dir, name), Mp3TagFixture.LameInfoFrame(576, 960, 2000));

    private void SaveAsOldProject(ChartProject project)
    {
        new RscpChartSerializer().Save(ProjectPath, project);
        var doc = XDocument.Load(ProjectPath);
        doc.Root!.Element("dcAudioTiming")?.Remove();
        doc.Save(ProjectPath);
    }

    private static ChartProject NewProject(string audio)
    {
        var project = new ChartProject { AudioFileName = audio };
        project.Beats.Add(new BeatMarker { Time = 1000 });
        project.Beats.Add(new BeatMarker { Time = 1500 });
        project.Bookmarks.Add(new Bookmark { Time = 2000 });
        project.Stems.Add(new Stem { Name = "drums", Path = "drums.wav", Offset = 10 });
        project.Stems.Add(new Stem { Name = "bass", Path = "bass.mp3", Offset = 10 });
        var arrangement = new Arrangement { Name = "Lead" };
        arrangement.Levels.Add(new ChartLevel());
        project.Arrangements.Add(arrangement);
        return project;
    }

    public void Dispose() => BestEffortDelete.Directory(_dir);
}
