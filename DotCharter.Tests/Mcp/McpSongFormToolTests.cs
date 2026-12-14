using System.Text.Json;
using DotCharter.Services.Audio.SongForm;
using DotCharter.Services.Export.Audio;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     <c>get_song_form</c> over a real MCP client (#1368): a 16-measure chart whose measures 1 to 4 come back as 9 to 12,
///     with a guitar stem that turns loud at measure 9 and a vocal stem that stays level, written as small WAVs in a temp
///     project folder. Nothing is separated; without stems the answer says so.
/// </summary>
public sealed class McpSongFormToolTests : IDisposable
{
    private const int Rate = 8000;
    private const int Measures = 16;
    private const double MeasureMs = 2000;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dc-songform-" + Guid.NewGuid().ToString("N"));

    public McpSongFormToolTests() => Directory.CreateDirectory(Path.Combine(_dir, "stems"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public async Task A_loudness_jump_at_a_measure_is_a_suggested_start_and_a_passage_that_comes_back_is_a_repeat()
    {
        WriteWav(Path.Combine(_dir, "stems", "guitar.wav"), m => m < 8 ? 0.01 : 0.5);
        WriteWav(Path.Combine(_dir, "stems", "vocals.wav"), _ => 0.1);
        var fixture = Song(new Stem { Name = "guitar", Path = "stems/guitar.wav" }, new Stem { Name = "vocals", Path = "stems/vocals.wav" });
        await using var rig = await McpTestRig.StartAsync(fixture);
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");

        var form = await rig.ReadAsync("get_song_form");

        Assert.Equal(["guitar", "vocals"], form.GetProperty("stems").EnumerateArray().Select(s => s.GetString()));
        Assert.False(form.TryGetProperty("noStems", out _), "a song with stems has no noStems note");
        var rows = form.GetProperty("measures").EnumerateArray().ToList();
        Assert.Equal(Measures, rows.Count);
        Assert.Equal(rows[0].GetProperty("pattern").GetInt32(), rows[8].GetProperty("pattern").GetInt32());
        Assert.NotEqual(rows[0].GetProperty("pattern").GetInt32(), rows[4].GetProperty("pattern").GetInt32());
        Assert.True(Db(rows[8], 0) - Db(rows[7], 0) > 25, "the guitar stem turns loud at measure 9");
        Assert.InRange(Db(rows[8], 1) - Db(rows[7], 1), -0.5, 0.5);

        var repeat = Assert.Single(form.GetProperty("repeats").EnumerateArray());
        Assert.Equal((1, 4, 9, 12), (repeat.GetProperty("fromMeasure").GetInt32(), repeat.GetProperty("toMeasure").GetInt32(),
            repeat.GetProperty("sameAsFrom").GetInt32(), repeat.GetProperty("sameAsTo").GetInt32()));

        var nine = form.GetProperty("boundaries").EnumerateArray().Single(b => b.GetProperty("measure").GetInt32() == 9);
        Assert.Equal(16000, nine.GetProperty("ms").GetDouble());
        Assert.True(nine.GetProperty("loudnessChangeDb").GetDouble() > 25);
        Assert.Equal(1, nine.GetProperty("score").GetDouble());
        Assert.DoesNotContain(form.GetProperty("boundaries").EnumerateArray(), b => b.GetProperty("measure").GetInt32() is 8 or 10);
    }

    [Fact]
    public async Task A_song_without_stems_says_so_and_still_reads_the_chart()
    {
        await using var rig = await McpTestRig.StartAsync(Song());
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");

        var form = await rig.ReadAsync("get_song_form", new { fromMeasure = 9, toMeasure = 12 });

        Assert.Empty(form.GetProperty("stems").EnumerateArray());
        Assert.Contains("no stems", form.GetProperty("noStems").GetString());
        var rows = form.GetProperty("measures").EnumerateArray().ToList();
        Assert.Equal([9, 10, 11, 12], rows.Select(r => r.GetProperty("measure").GetInt32()));
        Assert.All(rows, r => Assert.False(r.TryGetProperty("loudnessDb", out _)));
        Assert.Contains(form.GetProperty("boundaries").EnumerateArray(), b => b.GetProperty("measure").GetInt32() == 9);
        Assert.False(Directory.EnumerateFileSystemEntries(Path.Combine(_dir, "stems")).Any(), "the read wrote nothing");
    }

    [Fact]
    public async Task A_declared_stem_missing_on_disk_is_listed_with_its_reason()
    {
        await using var rig = await McpTestRig.StartAsync(Song(new Stem { Name = "drums", Path = "stems/drums.wav" }));
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");

        var form = await rig.ReadAsync("get_song_form");

        Assert.Contains("no stems", form.GetProperty("noStems").GetString());
        var skipped = Assert.Single(form.GetProperty("skippedStems").EnumerateArray());
        Assert.Equal("drums", skipped.GetProperty("name").GetString());
        Assert.Contains("not on disk", skipped.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Measures_out_of_order_are_refused()
    {
        await using var rig = await McpTestRig.StartAsync(Song());

        var (text, isError) = await rig.CallAsync("get_song_form", new { fromMeasure = 5, toMeasure = 2 });

        Assert.True(isError);
        Assert.Contains("fromMeasure", text);
    }

    [Fact]
    public void An_unchanged_stem_is_decoded_once_and_a_rewritten_one_again()
    {
        var path = Path.Combine(_dir, "stems", "bass.wav");
        WriteWav(path, _ => 0.2);
        var decodes = 0;
        var reader = new StemLoudnessReader(p =>
        {
            decodes++;
            return PcmAudioLoader.Load(p, []);
        });

        reader.Read(path, TestContext.Current.CancellationToken);
        reader.Read(path, TestContext.Current.CancellationToken);
        Assert.Equal(1, decodes);

        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddMinutes(1));
        reader.Read(path, TestContext.Current.CancellationToken);
        Assert.Equal(2, decodes);
    }

    private static double Db(JsonElement row, int stem) => row.GetProperty("loudnessDb")[stem].GetDouble();

    /// <summary>16 measures of 4/4 at 120 BPM, one note per measure: A B C D, E F G H, A B C D, I J K L.</summary>
    private static ChartProposalFixture Song(params Stem[] stems)
    {
        var fixture = new ChartProposalFixture();
        var project = fixture.Project;
        project.Beats.Clear();
        for (var beat = 0; beat < Measures * 4; beat++)
            project.Beats.Add(new BeatMarker { Time = beat * MeasureMs / 4, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4 });

        int[] frets = [1, 2, 3, 4, 5, 6, 7, 8, 1, 2, 3, 4, 9, 10, 11, 12];
        var level = fixture.Level;
        level.Notes.Clear();
        level.Chords.Clear();
        level.HandShapes.Clear();
        for (var m = 0; m < Measures; m++)
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(m * 4), StringIndex = 1, Fret = frets[m] });
        foreach (var stem in stems) project.Stems.Add(stem);
        return fixture;
    }

    /// <summary>A mono 16-bit WAV of the whole song: a 220 Hz sine at <paramref name="amplitude" /> per measure.</summary>
    private static void WriteWav(string path, Func<int, double> amplitude)
    {
        var count = (int)(Measures * MeasureMs / 1000 * Rate);
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8);
        w.Write(36 + count * 2);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(Rate);
        w.Write(Rate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(count * 2);
        for (var i = 0; i < count; i++)
        {
            var measure = (int)(i * 1000.0 / Rate / MeasureMs);
            w.Write((short)(amplitude(measure) * 32767 * Math.Sin(2 * Math.PI * 220 * i / Rate)));
        }
    }
}
