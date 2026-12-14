using DotCharter.Tests.Analysis;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     <c>stem_technique_hints</c> over synthetic stems (beats 500 ms apart): on a guitar part, a slide, a hammer-on the
///     chart already has, a bend, vibrato and an accent, each with its evidence, confidence, charted flag and edit, and a
///     step that propose_steps holds; on a bass, a slap and a pop told from finger plucks. Bad kinds and slap on a guitar
///     are refused, and a later read of the same stem file reuses the cached analysis.
/// </summary>
public sealed class McpStemTechniqueToolTests : IDisposable
{
    private const int Rate = McpAudioFixture.Rate;
    private readonly McpAudioFixture _audio = new();

    public void Dispose() => _audio.Dispose();

    [Fact]
    public async Task Pitch_and_dynamics_hints_name_their_note_evidence_and_edit_and_the_step_is_held()
    {
        await using var rig = await StartAsync(GuitarFixture(), GuitarStem());

        var answer = await rig.ReadAsync("stem_technique_hints", new { arrangement = 0, arrangementName = "Lead", stem = "bass" });

        Assert.False(answer.GetProperty("bass").GetBoolean());
        Assert.DoesNotContain("slap", answer.GetProperty("kinds").EnumerateArray().Select(k => k.GetString()));
        var hints = answer.GetProperty("hints").EnumerateArray().ToList();
        Assert.Equal([("1.2", "slide", false), ("2.4", "legato", true), ("3.2", "bend", false), ("4.1", "vibrato", false), ("4.4", "accent", false)],
            hints.Select(h => (h.GetProperty("at").GetString(), h.GetProperty("kind").GetString(), h.GetProperty("charted").GetBoolean())));
        var slide = hints[0];
        Assert.Equal(("2.1", 7), (slide.GetProperty("to").GetProperty("at").GetString(), slide.GetProperty("to").GetProperty("fret").GetInt32()));
        Assert.Equal((7, "2.1"), (slide.GetProperty("edit").GetProperty("techniques").GetProperty("slideTo").GetInt32(), slide.GetProperty("edit").GetProperty("endAt").GetString()));
        Assert.True(slide.GetProperty("evidence").TryGetProperty("readingsBetween", out var between) && between.GetDouble() >= 3, slide.ToString());
        Assert.InRange(slide.GetProperty("confidence").GetDouble(), 0.4, 1);
        Assert.False(hints[1].TryGetProperty("edit", out _), "a charted hint carries no edit");
        Assert.Equal(1, hints[2].GetProperty("edit").GetProperty("techniques").GetProperty("bendPoints")[1].GetProperty("step").GetDouble());
        Assert.True(hints[3].GetProperty("edit").GetProperty("techniques").GetProperty("vibrato").GetBoolean());
        Assert.True(hints[4].GetProperty("evidence").GetProperty("deltaDb").GetDouble() >= 6);
        Assert.Equal(1, answer.GetProperty("counts").GetProperty("legato").GetInt32());
        Assert.Equal(4, answer.GetProperty("notCharted").GetInt32());

        var step = answer.GetProperty("step");
        Assert.Equal(4, step.GetProperty("edits").GetArrayLength());
        var proposal = await rig.ReadAsync("propose_steps", new { projectRevision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64(), steps = new[] { step } });
        Assert.True(proposal.GetProperty("status").GetString() == "held", proposal.ToString());

        var only = await rig.ReadAsync("stem_technique_hints", new { arrangement = 0, arrangementName = "Lead", stem = "bass", kinds = new[] { "bend", "accent" } });
        Assert.Equal(["bend", "accent"], only.GetProperty("hints").EnumerateArray().Select(h => h.GetProperty("kind").GetString()));
        var (unknown, unknownError) = await rig.CallAsync("stem_technique_hints", new { arrangement = 0, arrangementName = "Lead", stem = "bass", kinds = new[] { "tap" } });
        Assert.True(unknownError, unknown);
        var (slap, slapError) = await rig.CallAsync("stem_technique_hints", new { arrangement = 0, arrangementName = "Lead", stem = "bass", kinds = new[] { "slap" } });
        Assert.True(slapError && slap.Contains("bass", StringComparison.Ordinal), slap);
    }

    [Fact]
    public async Task On_a_bass_a_slap_and_a_pop_are_told_from_finger_plucks()
    {
        // Beats 1 to 6: finger on string 0, slap on string 0 (charted), finger on 1 and 2, finger and pop on string 3.
        var fixture = Fixture([(1, 0, 5, 0), (2, 0, 5, 0), (3, 1, 5, 0), (4, 2, 5, 0), (5, 3, 5, 0), (6, 3, 5, 0)]);
        fixture.Arrangement.ArrangementType = ArrangementType.Bass;
        fixture.Arrangement.Tuning = ["E", "A", "D", "G"];
        fixture.Level.Notes[1].BassPicking = BassPickingType.Slap;
        var audio = new float[4 * Rate];
        for (var beat = 1; beat <= 6; beat++)
        {
            StemTechniqueTests.AddTone(audio, beat * 0.5, 0.45, _ => 33, decay: 0.6);
            if (beat is 2 or 6) StemTechniqueTests.AddSlap(audio, beat * 0.5);
        }

        await using var rig = await StartAsync(fixture, audio);

        var answer = await rig.ReadAsync("stem_technique_hints", new { arrangement = 0, arrangementName = "Lead", stem = "bass", kinds = new[] { "slap", "pop" } });

        Assert.True(answer.GetProperty("bass").GetBoolean());
        var hints = answer.GetProperty("hints").EnumerateArray().ToList();
        Assert.Equal([("1.3", "slap", true), ("2.3", "pop", false)],
            hints.Select(h => (h.GetProperty("at").GetString(), h.GetProperty("kind").GetString(), h.GetProperty("charted").GetBoolean())));
        Assert.True(hints[1].GetProperty("evidence").GetProperty("brightnessHz").GetDouble() >= 700);
        var edit = Assert.Single(answer.GetProperty("step").GetProperty("edits").EnumerateArray());
        Assert.True(edit.GetProperty("techniques").GetProperty("pop").GetBoolean());
    }

    [Fact]
    public async Task A_later_read_of_the_same_stem_file_reuses_the_cached_analysis()
    {
        var audio = GuitarStem();
        await using var rig = await StartAsync(GuitarFixture(), audio);
        await rig.ReadAsync("check_stem_notes", new { arrangement = 0, arrangementName = "Lead", stem = "bass" });

        // Silence the file but keep its size and write time: only a cached analysis still hears the techniques.
        var path = Path.Combine(_audio.Folder, "stems", "bass.wav");
        var stamp = File.GetLastWriteTimeUtc(path);
        _audio.Write(Path.Combine("stems", "bass.wav"), new float[audio.Length]);
        File.SetLastWriteTimeUtc(path, stamp);

        var answer = await rig.ReadAsync("stem_technique_hints", new { arrangement = 0, arrangementName = "Lead", stem = "bass" });
        Assert.Equal(5, answer.GetProperty("hints").GetArrayLength());
    }

    // String 0 fret 5 is A2 (hand at fret 5, at 7 for beats 4 and 5): beat 1 slides to beat 4 fret 7 (uncharted, held a beat); beat 6, then beat 7 fret 8 a charted hammer-on;
    // beat 9 held 2 beats (bent in the stem); beat 12 held 2 beats (vibrato); beat 15 (accented).
    private static ChartProposalFixture GuitarFixture()
    {
        var fixture = Fixture([(1, 0, 5, 0), (4, 0, 7, 1), (6, 0, 5, 0), (7, 0, 8, 0), (9, 0, 5, 2), (12, 0, 5, 2), (15, 0, 5, 0)]);
        fixture.Level.Notes[3].Hopo = HopoType.HammerOn;
        fixture.Level.Anchors.Clear();
        fixture.Level.Anchors.Add(new FretAnchor(ChartProposalFixture.At(0), 5, 4));
        fixture.Level.Anchors.Add(new FretAnchor(ChartProposalFixture.At(4), 7, 4));
        fixture.Level.Anchors.Add(new FretAnchor(ChartProposalFixture.At(6), 5, 4));
        return fixture;
    }

    private static float[] GuitarStem()
    {
        var audio = new float[9 * Rate];
        StemTechniqueTests.AddTone(audio, 0.5, 2.0, t => t < 1.35 ? 45 : t < 1.5 ? 45 + 2 * (t - 1.35) / 0.15 : 47);
        StemTechniqueTests.AddTone(audio, 3.0, 1.0, t => t < 0.5 ? 45 : 48);
        StemTechniqueTests.AddTone(audio, 4.5, 1.0, t => t < 0.2 ? 45 : t < 0.3 ? 45 + (t - 0.2) / 0.1 : 46);
        StemTechniqueTests.AddTone(audio, 6.0, 1.2, t => t < 0.15 ? 45 : 45 + 0.3 * Math.Sin(2 * Math.PI * 6 * (t - 0.15)));
        StemTechniqueTests.AddTone(audio, 7.5, 0.6, _ => 45, 0.9f);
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
