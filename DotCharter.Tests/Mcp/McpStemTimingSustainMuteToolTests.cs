using DotCharter.Analysis.Features;
using DotCharter.Tests.Analysis;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Three stem reads over synthetic bass stems (beats 500 ms apart, four to a measure): <c>check_stem_notes</c> tells a
///     measure played 30 ms late (the beat map) from one note played late; <c>suggest_stem_sustains</c> reads held notes
///     of known lengths and gives the step that sets them; <c>find_stem_mutes</c> finds two dead hits, one under a pitched
///     chart note and one with none, and no pitched pluck. A later read of the same stem file reuses the cached analysis.
/// </summary>
public sealed class McpStemTimingSustainMuteToolTests : IDisposable
{
    private const int Rate = McpAudioFixture.Rate;
    private readonly McpAudioFixture _audio = new();

    public void Dispose() => _audio.Dispose();

    [Fact]
    public async Task A_measure_played_30_ms_late_is_the_beat_map_and_one_late_note_is_the_note()
    {
        // Notes on beats 1 to 11; the stem plays measure 2 (beats 4 to 7) 30 ms late and beat 9 alone 35 ms late.
        var fixture = Fixture([.. Enumerable.Range(1, 11).Select(b => (b, 1, 0, 0))]);
        fixture.Arrangement.EventPoints.Clear();
        fixture.Arrangement.EventPoints.Add(new EventPoint { Position = ChartProposalFixture.At(0), Section = "intro" });
        fixture.Arrangement.EventPoints.Add(new EventPoint { Position = ChartProposalFixture.At(8), Section = "verse" });
        var audio = new float[7 * Rate];
        for (var beat = 1; beat <= 11; beat++)
        {
            var late = beat is >= 4 and <= 7 ? 30 : beat == 9 ? 35 : 0;
            AnalysisTestSignals.AddPluck(audio, (beat * 500 + late) / 1000.0, StemPitchTrack.Hz(45), 0.6); // rings past the next pluck, so its end is no click at a note
        }

        await using var rig = await StartAsync(fixture, audio);

        var answer = await rig.ReadAsync("check_stem_notes", new { arrangement = 0, arrangementName = "Lead", stem = "bass" });

        Assert.Equal(20, answer.GetProperty("offsetThresholdMs").GetDouble());
        var bar = Assert.Single(answer.GetProperty("offBars").EnumerateArray());
        Assert.Equal(2, bar.GetProperty("measure").GetInt32());
        Assert.InRange(bar.GetProperty("medianOffsetMs").GetDouble(), 22, 40);
        var rows = answer.GetProperty("notes").EnumerateArray().ToDictionary(r => r.GetProperty("ms").GetDouble(), r => r.GetProperty("timing").GetString());
        Assert.Equal(new Dictionary<double, string?> { [2000] = "bar", [2500] = "bar", [3000] = "bar", [3500] = "bar", [4500] = "note" }, rows);
        var counts = answer.GetProperty("counts");
        Assert.Equal((4, 1), (counts.GetProperty("offBar").GetInt32(), counts.GetProperty("offNote").GetInt32()));
        var sections = answer.GetProperty("sections").EnumerateArray().ToList();
        Assert.Equal(["intro", "verse"], sections.Select(s => s.GetProperty("section").GetString()));
        Assert.Equal((7, 0, 4), (sections[0].GetProperty("plucks").GetInt32(), sections[0].GetProperty("early").GetInt32(), sections[0].GetProperty("late").GetInt32()));
        Assert.Equal((4, 0, 1), (sections[1].GetProperty("plucks").GetInt32(), sections[1].GetProperty("early").GetInt32(), sections[1].GetProperty("late").GetInt32()));
    }

    [Fact]
    public async Task Held_notes_of_known_lengths_get_those_sustains_and_one_step_sets_them()
    {
        // Chart (string, fret, sustain in beats) against what the stem holds:
        //   beat 1  A2, no sustain    stem: 800 ms
        //   beat 4  E2, 4 beats       stem: 1300 ms
        //   beat 8  A2, 2 beats       stem: 200 ms (too short for a sustain)
        //   beat 11 E2, 2 beats       stem: 1000 ms (already right)
        var fixture = Fixture([(1, 1, 0, 0), (4, 0, 0, 4), (8, 1, 0, 2), (11, 0, 0, 2)]);
        var audio = new float[8 * Rate];
        StemTimingSustainMuteTests.AddHeld(audio, 0.5, StemPitchTrack.Hz(45), 0.8);
        StemTimingSustainMuteTests.AddHeld(audio, 2.0, StemPitchTrack.Hz(40), 1.3);
        StemTimingSustainMuteTests.AddHeld(audio, 4.0, StemPitchTrack.Hz(45), 0.2);
        StemTimingSustainMuteTests.AddHeld(audio, 5.5, StemPitchTrack.Hz(40), 1.0);
        await using var rig = await StartAsync(fixture, audio);

        var answer = await rig.ReadAsync("suggest_stem_sustains", new { arrangement = 0, arrangementName = "Lead", stem = "bass" });

        Assert.Equal(4, answer.GetProperty("checked").GetInt32());
        var rows = answer.GetProperty("notes").EnumerateArray().ToDictionary(r => r.GetProperty("ms").GetDouble());
        Assert.Equal([500.0, 2000, 4000], rows.Keys);
        Assert.InRange(rows[500].GetProperty("ringMs").GetDouble(), 760, 840);
        Assert.InRange(rows[2000].GetProperty("ringMs").GetDouble(), 1260, 1340);
        Assert.InRange(rows[500].GetProperty("suggestedMs").GetDouble(), 750, 850);
        Assert.InRange(rows[2000].GetProperty("suggestedMs").GetDouble(), 1250, 1350);
        Assert.Equal(0, rows[4000].GetProperty("suggestedMs").GetDouble());
        Assert.Equal("3.1", rows[4000].GetProperty("endAt").GetString()); // no sustain: ends where it starts
        Assert.Equal(2000, rows[2000].GetProperty("sustainMs").GetDouble());

        var step = answer.GetProperty("step");
        Assert.Equal("notes", step.GetProperty("op").GetString());
        var edits = step.GetProperty("edits").EnumerateArray().ToList();
        Assert.Equal(["1.2", "2.1", "3.1"], edits.Select(e => e.GetProperty("at").GetString()));
        Assert.All(edits, e => Assert.Equal("set", e.GetProperty("kind").GetString()));

        var (bad, error) = await rig.CallAsync("suggest_stem_sustains", new { arrangement = 0, arrangementName = "Lead", stem = "bass", dropDb = 3.0 });
        Assert.True(error, bad);
        var (mix, mixError) = await rig.CallAsync("suggest_stem_sustains", new { arrangement = 0, arrangementName = "Lead", stem = "song" });
        Assert.True(mixError, mix);
    }

    [Fact]
    public async Task Two_dead_hits_are_hinted_and_no_pitched_note_or_chart_mute_is()
    {
        await using var rig = await StartAsync(MuteFixture(), MuteStem());

        var answer = await rig.ReadAsync("find_stem_mutes", new { arrangement = 0, arrangementName = "Lead", stem = "bass" });

        var hits = answer.GetProperty("hits").EnumerateArray().ToList();
        Assert.Equal(2, hits.Count);
        Assert.InRange(hits[0].GetProperty("ms").GetDouble(), 2480, 2520);
        Assert.Equal("pitched-note", hits[0].GetProperty("kind").GetString());
        Assert.Equal("2.2", hits[0].GetProperty("chartNote").GetProperty("at").GetString());
        Assert.InRange(hits[1].GetProperty("ms").GetDouble(), 2980, 3020);
        Assert.Equal("no-note", hits[1].GetProperty("kind").GetString());
        Assert.Equal(1, answer.GetProperty("alreadyMuted").GetInt32());

        var (bad, error) = await rig.CallAsync("find_stem_mutes", new { arrangement = 0, arrangementName = "Lead", stem = "bass", toleranceMs = 1.0 });
        Assert.True(error, bad);
    }

    [Fact]
    public async Task A_later_read_of_the_same_stem_file_reuses_the_cached_analysis()
    {
        var audio = MuteStem();
        await using var rig = await StartAsync(MuteFixture(), audio);
        await rig.ReadAsync("suggest_stem_sustains", new { arrangement = 0, arrangementName = "Lead", stem = "bass" });

        // Silence the file but keep its size and write time: only a cached analysis still hears the hits.
        var path = Path.Combine(_audio.Folder, "stems", "bass.wav");
        var stamp = File.GetLastWriteTimeUtc(path);
        _audio.Write(Path.Combine("stems", "bass.wav"), new float[audio.Length]);
        File.SetLastWriteTimeUtc(path, stamp);

        var answer = await rig.ReadAsync("find_stem_mutes", new { arrangement = 0, arrangementName = "Lead", stem = "bass" });
        Assert.Equal(2, answer.GetProperty("hits").GetArrayLength());
    }

    // Notes on beats 1, 3, 7 and 9 played as the stem plays them; beat 5 is a pitched note on the first dead hit; beat
    // 12 is a chart mute on the third dead hit.
    private static ChartProposalFixture MuteFixture()
    {
        var fixture = Fixture([(1, 0, 0, 0), (3, 1, 0, 0), (5, 1, 2, 0), (7, 0, 0, 0), (9, 1, 2, 0)]);
        fixture.Level.Notes.Add(new GuitarNote { Position = ChartProposalFixture.At(12), StringIndex = 1, Fret = 5, Mute = MuteType.Full });
        return fixture;
    }

    // Pitched plucks at 0.5, 1.5, 3.5 and 4.5 s (each rings into silence without a click), dead hits at 2.5, 3.0 and 6.0 s.
    private static float[] MuteStem()
    {
        var audio = new float[7 * Rate];
        AnalysisTestSignals.AddPluck(audio, 0.5, StemPitchTrack.Hz(40), 1.0);
        AnalysisTestSignals.AddPluck(audio, 1.5, StemPitchTrack.Hz(45), 0.9);
        AnalysisTestSignals.AddPluck(audio, 3.5, StemPitchTrack.Hz(40), 1.0);
        AnalysisTestSignals.AddPluck(audio, 4.5, StemPitchTrack.Hz(47), 1.0);
        StemTimingSustainMuteTests.AddDeadHit(audio, 2.5, 1, 0.25f);
        StemTimingSustainMuteTests.AddDeadHit(audio, 3.0, 2, 0.25f);
        StemTimingSustainMuteTests.AddDeadHit(audio, 6.0, 3, 0.25f);
        return audio;
    }

    private static ChartProposalFixture Fixture((int Beat, int String, int Fret, int Sustain)[] notes)
    {
        var fixture = new ChartProposalFixture();
        fixture.Level.Notes.Clear();
        fixture.Level.Chords.Clear();
        fixture.Level.HandShapes.Clear();
        foreach (var (beat, s, f, sustain) in notes)
        {
            fixture.Level.Notes.Add(new GuitarNote { Position = ChartProposalFixture.At(beat), StringIndex = s, Fret = f, Sustain = new FractionalPosition(sustain) });
        }

        return fixture;
    }

    private async Task<McpTestRig> StartAsync(ChartProposalFixture fixture, float[] audio)
    {
        _audio.Write(Path.Combine("stems", "bass.wav"), audio);
        _audio.Write("song.wav", audio);
        fixture.Project.Stems.Add(new Stem { Name = "bass", Path = "stems/bass.wav" });
        var rig = await McpTestRig.StartAsync(fixture, tempo: _audio.Sources);
        rig.Chart.ProjectPath = _audio.ProjectPath;
        return rig;
    }
}
