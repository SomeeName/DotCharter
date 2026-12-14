using DotCharter.Analysis.Features;
using DotCharter.Tests.Analysis;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     <c>check_stem_notes</c> over a synthetic bass stem that plays the chart's notes except two: one where the chart
///     has another note and one where it has the octave. The tool flags exactly those two with the note the stem plays,
///     gives every note its pluck's offset, and refuses the mix, a missing stem and an Opus file without separating anything.
/// </summary>
public sealed class McpStemNoteCheckToolTests : IDisposable
{
    private const int Rate = McpAudioFixture.Rate;
    private readonly McpAudioFixture _audio = new();

    public void Dispose() => _audio.Dispose();

    [Fact]
    public async Task A_wrong_note_and_a_wrong_octave_are_flagged_with_the_note_the_stem_plays()
    {
        var (rig, played) = await StartAsync(extraOnsetMs: null);
        await using var owned = rig;

        var answer = await rig.ReadAsync("check_stem_notes", new { arrangement = 0, arrangementName = "Lead", stem = "bass" });

        Assert.Equal("bass", answer.GetProperty("stem").GetString());
        Assert.Equal(played.Count, answer.GetProperty("checked").GetInt32());
        var rows = answer.GetProperty("notes").EnumerateArray().ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal("pitch", rows[0].GetProperty("verdict").GetString());
        Assert.Equal(played[WrongPitch], rows[0].GetProperty("heardMidi").GetInt32());
        Assert.Equal(Beat(WrongPitch), rows[0].GetProperty("ms").GetDouble());
        Assert.Equal("octave", rows[1].GetProperty("verdict").GetString());
        Assert.Equal(played[WrongOctave], rows[1].GetProperty("heardMidi").GetInt32());
        Assert.Equal(played[WrongOctave] - 12, rows[1].GetProperty("midi").GetInt32());
        Assert.Equal(played.Count - 2, answer.GetProperty("counts").GetProperty("ok").GetInt32());
    }

    [Fact]
    public async Task All_lists_every_note_with_its_pluck_offset_and_the_drift()
    {
        var (rig, _) = await StartAsync(extraOnsetMs: 6250);
        await using var owned = rig;

        var answer = await rig.ReadAsync("check_stem_notes",
            new { arrangement = 0, arrangementName = "Lead", stem = "bass", all = true, fromMeasure = 1, toMeasure = 2 });

        var rows = answer.GetProperty("notes").EnumerateArray().ToList();
        Assert.Equal(7, rows.Count); // beats 1 to 7 lie in measures 1 and 2
        Assert.All(rows, r => Assert.InRange(r.GetProperty("pluckOffsetMs").GetDouble(), -15, 15));
        Assert.Equal(0, answer.GetProperty("counts").GetProperty("noPluck").GetInt32());
        var drift = Assert.Single(answer.GetProperty("drift").EnumerateArray());
        Assert.Equal(7, drift.GetProperty("plucks").GetInt32());
        Assert.InRange(drift.GetProperty("medianOffsetMs").GetDouble(), -15, 15);
    }

    [Fact]
    public async Task The_mix_a_missing_stem_and_an_Opus_stem_are_refused_and_nothing_is_separated()
    {
        var (rig, _) = await StartAsync(extraOnsetMs: null, new Stem { Name = "guitar", Path = "stems/guitar.opus" });
        await using var owned = rig;
        await File.WriteAllBytesAsync(Path.Combine(_audio.Folder, "stems", "guitar.opus"), [1, 2, 3], TestContext.Current.CancellationToken);

        var (mix, mixError) = await rig.CallAsync("check_stem_notes", new { arrangement = 0, arrangementName = "Lead", stem = "song" });
        var (missing, missingError) = await rig.CallAsync("check_stem_notes", new { arrangement = 0, arrangementName = "Lead", stem = "drums" });
        var (opus, opusError) = await rig.CallAsync("check_stem_notes", new { arrangement = 0, arrangementName = "Lead", stem = "guitar" });

        Assert.True(mixError, mix);
        Assert.Contains("never the mix", mix, StringComparison.Ordinal);
        Assert.True(missingError, missing);
        Assert.Contains("separate_stems", missing, StringComparison.Ordinal);
        Assert.True(opusError, opus);
        Assert.Contains("Opus", opus, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_audio.Folder, "stems", "drums.wav")));
    }

    private const int WrongPitch = 3;
    private const int WrongOctave = 6;

    private static double Beat(int i) => (i + 1) * 500.0;

    // Ten single notes on beats 1 to 10 on the two low strings; the stem plays them all, but the chart has note 3 two
    // frets up and note 6 an octave down (fret 12 less), so the stem plays what the chart should say.
    private async Task<(McpTestRig Rig, List<int> Played)> StartAsync(double? extraOnsetMs, params Stem[] more)
    {
        var fixture = new ChartProposalFixture();
        var level = fixture.Level;
        level.Notes.Clear();
        level.Chords.Clear();
        level.HandShapes.Clear();
        int[][] notes = [[0, 0], [0, 3], [0, 5], [0, 7], [1, 0], [1, 2], [1, 15], [1, 5], [0, 12], [1, 7]];
        var played = new List<int>();
        for (var i = 0; i < notes.Length; i++)
        {
            var (s, f) = (notes[i][0], notes[i][1]);
            played.Add(SoundingPitch.SoundingMidiFor(fixture.Arrangement, s, f)!.Value);
            var charted = i == WrongPitch ? f + 2 : i == WrongOctave ? f - 12 : f;
            level.Notes.Add(new GuitarNote { Position = ChartProposalFixture.At(i + 1), StringIndex = s, Fret = charted });
        }

        var audio = new float[(int)(7.5 * Rate)];
        for (var i = 0; i < played.Count; i++) AnalysisTestSignals.AddPluck(audio, Beat(i) / 1000, StemPitchTrack.Hz(played[i]), 0.45);
        if (extraOnsetMs is { } extra) AnalysisTestSignals.AddPluck(audio, extra / 1000, StemPitchTrack.Hz(45), 0.2);
        _audio.Write(Path.Combine("stems", "bass.wav"), audio);
        _audio.Write("song.wav", audio);
        fixture.Project.Stems.Add(new Stem { Name = "bass", Path = "stems/bass.wav" });
        foreach (var stem in more) fixture.Project.Stems.Add(stem);
        var rig = await McpTestRig.StartAsync(fixture, tempo: _audio.Sources);
        rig.Chart.ProjectPath = _audio.ProjectPath;
        return (rig, played);
    }
}
