using System.Text.Json;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     <c>get_song_form</c> with <c>audio: true</c> (#1389): per measure, whether the vocal and the guitar stem are present
///     and how many onsets each stem has, read from small WAV stems written in the test. The vocal stem is loud only in
///     measures 5 to 8; the guitar stem plays four short hits a measure in measures 1 to 4 and is silent after.
/// </summary>
public sealed class McpSongFormAudioTests : IDisposable
{
    private const int Rate = 8000;
    private const int Measures = 8;
    private const double MeasureMs = 2000;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dc-songaudio-" + Guid.NewGuid().ToString("N"));

    public McpSongFormAudioTests() => Directory.CreateDirectory(Path.Combine(_dir, "stems"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public async Task Vocals_are_present_only_where_the_vocal_stem_is_loud_and_onsets_sit_where_the_hits_are()
    {
        // Vocals: a quiet bleed (about -63 dB) in measures 1 to 4, a loud sine from measure 5 on.
        WriteWav("vocals.wav", ms => (ms / MeasureMs < 4 ? 0.001 : 0.3) * Math.Sin(2 * Math.PI * 220 * ms / 1000));
        // Guitar: a 100 ms burst on every beat (500 ms) of measures 1 to 4, then silence.
        WriteWav("guitar.wav", ms => ms < 4 * MeasureMs && ms % 500 < 100 ? 0.5 * Math.Sin(2 * Math.PI * 330 * ms / 1000) : 0);
        await using var rig = await McpTestRig.StartAsync(Song(new Stem { Name = "guitar", Path = "stems/guitar.wav" },
            new Stem { Name = "vocals", Path = "stems/vocals.wav" }));
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");

        var form = await rig.ReadAsync("get_song_form", new { audio = true });

        var rows = form.GetProperty("measures").EnumerateArray().ToList();
        Assert.Equal([false, false, false, false, true, true, true, true], rows.Select(r => r.GetProperty("vocals").GetBoolean()));
        Assert.Equal([true, true, true, true, false, false, false, false], rows.Select(r => r.GetProperty("guitar").GetBoolean()));
        Assert.Equal([4, 4, 4, 4, 0, 0, 0, 0], rows.Select(r => Onsets(r, 0)));
        Assert.All(rows.Skip(4), r => Assert.True(r.GetProperty("vocalsDb").GetDouble() > -20, "the loud vocal stem reads loud"));
        Assert.All(rows.Take(4), r => Assert.True(r.GetProperty("vocalsDb").GetDouble() < -50, "the bleed reads quiet"));
    }

    [Fact]
    public async Task Without_audio_the_rows_carry_no_audio_facts()
    {
        WriteWav("vocals.wav", ms => 0.3 * Math.Sin(2 * Math.PI * 220 * ms / 1000));
        await using var rig = await McpTestRig.StartAsync(Song(new Stem { Name = "vocals", Path = "stems/vocals.wav" }));
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");

        var form = await rig.ReadAsync("get_song_form");

        Assert.All(form.GetProperty("measures").EnumerateArray(), r =>
        {
            Assert.False(r.TryGetProperty("vocals", out _));
            Assert.False(r.TryGetProperty("onsets", out _));
        });
    }

    [Fact]
    public async Task A_song_without_a_vocal_or_guitar_stem_leaves_those_facts_out()
    {
        WriteWav("drums.wav", ms => ms % 500 < 100 ? 0.5 * Math.Sin(2 * Math.PI * 100 * ms / 1000) : 0);
        await using var rig = await McpTestRig.StartAsync(Song(new Stem { Name = "drums", Path = "stems/drums.wav" }));
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");

        var form = await rig.ReadAsync("get_song_form", new { audio = true });

        var first = form.GetProperty("measures")[0];
        Assert.False(first.TryGetProperty("vocals", out _));
        Assert.False(first.TryGetProperty("guitar", out _));
        Assert.Equal(4, Onsets(first, 0));
    }

    private static int Onsets(JsonElement row, int stem) => row.GetProperty("onsets")[stem].GetInt32();

    /// <summary>Eight measures of 4/4 at 120 BPM, one note per measure.</summary>
    private static ChartProposalFixture Song(params Stem[] stems)
    {
        var fixture = new ChartProposalFixture();
        var project = fixture.Project;
        project.Beats.Clear();
        for (var beat = 0; beat < Measures * 4; beat++)
            project.Beats.Add(new BeatMarker { Time = beat * MeasureMs / 4, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4 });
        foreach (var stem in stems) project.Stems.Add(stem);
        return fixture;
    }

    /// <summary>A mono 16-bit WAV of the whole song; <paramref name="sample" /> gives the value (full scale 1) at a time in ms.</summary>
    private void WriteWav(string name, Func<double, double> sample)
    {
        var count = (int)(Measures * MeasureMs / 1000 * Rate);
        using var w = new BinaryWriter(File.Create(Path.Combine(_dir, "stems", name)));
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
        for (var i = 0; i < count; i++) w.Write((short)(sample(i * 1000.0 / Rate) * 32767));
    }
}
