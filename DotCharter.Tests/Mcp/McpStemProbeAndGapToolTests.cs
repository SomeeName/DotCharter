using System.Text.Json;
using DotCharter.Analysis.Features;
using DotCharter.Tests.Analysis;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     The stem tools over one synthetic bass stem and a chart that disagrees with it in known ways: a long note the stem
///     re-plucks inside, a note the stem does not pluck (it holds the note before), a wrong note, a note with nothing
///     behind it and a wrong octave. <c>check_stem_notes</c> gives each note its pitch and pluck verdict,
///     <c>probe_stem_pitch</c> ranks candidates and reads a slide-in, <c>find_stem_gaps</c> finds both kinds of gap with
///     the step that would fix each.
/// </summary>
public sealed class McpStemProbeAndGapToolTests : IDisposable
{
    private const int Rate = McpAudioFixture.Rate;
    private readonly McpAudioFixture _audio = new();

    public void Dispose() => _audio.Dispose();

    [Fact]
    public async Task Check_stem_notes_gives_each_note_a_pitch_and_a_pluck_verdict()
    {
        await using var rig = await StartAsync();

        var answer = await rig.ReadAsync("check_stem_notes", new { arrangement = 0, arrangementName = "Lead", stem = "bass", all = true });

        var rows = answer.GetProperty("notes").EnumerateArray().ToDictionary(r => r.GetProperty("ms").GetDouble());
        Assert.Equal(6, rows.Count);
        Assert.Equal(("ok", true), Verdict(rows[500]));
        Assert.Equal(("ok", true), Verdict(rows[2000]));
        Assert.Equal(("ok", false), Verdict(rows[2500])); // the stem still holds A2 but plucks nothing
        Assert.Equal(("pitch", true), Verdict(rows[3000]));
        Assert.Equal(("pitch", false), Verdict(rows[3500]));
        Assert.Equal(("octave", true), Verdict(rows[4500]));
        Assert.InRange(rows[2000].GetProperty("pluckOffsetMs").GetDouble(), -15, 15);
        Assert.Equal(2, answer.GetProperty("counts").GetProperty("noPluck").GetInt32());
    }

    [Fact]
    public async Task Probe_stem_pitch_ranks_candidates_and_reads_a_slide_in()
    {
        await using var rig = await StartAsync();

        var steady = await rig.ReadAsync("probe_stem_pitch", new { stem = "bass", at = "2.1", candidates = new[] { "A#2", "A2", "45", "A1" } });
        var slide = await rig.ReadAsync("probe_stem_pitch", new { stem = "bass", ms = 5500.0, slide = true });

        var ranked = steady.GetProperty("candidates").EnumerateArray().Select(c => c.GetProperty("midi").GetInt32()).ToList();
        Assert.Equal(3, ranked.Count); // duplicates are scored once
        Assert.Equal(45, ranked[0]);
        Assert.Equal(0, steady.GetProperty("candidates")[0].GetProperty("db").GetDouble());
        Assert.Equal("A2", steady.GetProperty("measured").GetProperty("note").GetString());
        Assert.InRange(steady.GetProperty("measured").GetProperty("cents").GetInt32(), -10, 10);
        Assert.False(steady.TryGetProperty("slide", out var none) && none.ValueKind != JsonValueKind.Null);
        Assert.Equal("D2", slide.GetProperty("slide").GetProperty("settlesOn").GetString());
        Assert.InRange(slide.GetProperty("slide").GetProperty("steps")[0].GetProperty("midi").GetDouble(), 35.6, 37.0);

        var (bad, error) = await rig.CallAsync("probe_stem_pitch", new { stem = "bass", ms = 500.0, candidates = new[] { "H2" } });
        Assert.True(error, bad);
        Assert.Contains("note name", bad, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Find_stem_gaps_reports_a_re_pluck_inside_a_held_note_and_notes_with_no_pluck()
    {
        await using var rig = await StartAsync();

        var answer = await rig.ReadAsync("find_stem_gaps", new { arrangement = 0, arrangementName = "Lead", stem = "bass" });

        var extra = answer.GetProperty("extraPlucks").EnumerateArray().ToList();
        var repluck = Assert.Single(extra, e => e.GetProperty("kind").GetString() == "re-pluck");
        Assert.InRange(repluck.GetProperty("ms").GetDouble(), 1240, 1265);
        Assert.Equal("E2", repluck.GetProperty("heard").GetString());
        Assert.Equal("1.2", repluck.GetProperty("heldNote").GetProperty("at").GetString());
        var edits = repluck.GetProperty("step").GetProperty("edits");
        Assert.Equal("notes", repluck.GetProperty("step").GetProperty("op").GetString());
        Assert.Equal(["set", "add"], edits.EnumerateArray().Select(e => e.GetProperty("kind").GetString()));

        var missing = answer.GetProperty("missingPlucks").EnumerateArray().ToDictionary(m => m.GetProperty("ms").GetDouble(), m => m.GetProperty("kind").GetString());
        Assert.Equal("same-pitch", missing[2500]);
        Assert.Equal("unexplained", missing[3500]);
        Assert.Equal(2, missing.Count);
    }

    private static (string, bool) Verdict(JsonElement row) =>
        (row.GetProperty("verdict").GetString()!, row.TryGetProperty("pluckOffsetMs", out var offset) && offset.ValueKind != JsonValueKind.Null);

    // Beats are 500 ms apart (ChartProposalFixture). Chart, string 0 = E2 and string 1 = A2:
    //   beat 1  E2 held to beat 4   stem: E2 at 500, re-plucked at 1250 (inside the held note)
    //   beat 4  A2                  stem: A2 at 2000, held to 3000
    //   beat 5  A2                  stem: no pluck (still holding A2)
    //   beat 6  B2 (A string 2)     stem: A2 at 3000, held to 4000 (wrong pitch)
    //   beat 7  G2                  stem: nothing new (no pluck)
    //   beat 9  B3 (A string 14)    stem: B2 at 4500 (wrong octave)
    //   stem only: a slide-in at 5500 from C2 up to D2.
    private async Task<McpTestRig> StartAsync()
    {
        var fixture = new ChartProposalFixture();
        var level = fixture.Level;
        level.Notes.Clear();
        level.Chords.Clear();
        level.HandShapes.Clear();
        (int Beat, int String, int Fret, int Sustain)[] notes = [(1, 0, 0, 3), (4, 1, 0, 0), (5, 1, 0, 0), (6, 1, 2, 0), (7, 0, 3, 0), (9, 1, 14, 0)];
        foreach (var (beat, s, f, sustain) in notes)
        {
            level.Notes.Add(new GuitarNote { Position = ChartProposalFixture.At(beat), StringIndex = s, Fret = f, Sustain = new FractionalPosition(sustain) });
        }

        var audio = new float[7 * Rate];
        AnalysisTestSignals.AddPluck(audio, 0.5, StemPitchTrack.Hz(40), 1.75);
        AnalysisTestSignals.AddPluck(audio, 1.25, StemPitchTrack.Hz(40), 0.75);
        AnalysisTestSignals.AddPluck(audio, 2.0, StemPitchTrack.Hz(45), 1.0);
        AnalysisTestSignals.AddPluck(audio, 3.0, StemPitchTrack.Hz(45), 1.0);
        AnalysisTestSignals.AddPluck(audio, 4.5, StemPitchTrack.Hz(47), 0.45);
        StemPitchProbeTests.AddGlide(audio, 5.5, 36, 38, 0.12, 1.0);
        _audio.Write(Path.Combine("stems", "bass.wav"), audio);
        _audio.Write("song.wav", audio);
        fixture.Project.Stems.Add(new Stem { Name = "bass", Path = "stems/bass.wav" });
        var rig = await McpTestRig.StartAsync(fixture, tempo: _audio.Sources);
        rig.Chart.ProjectPath = _audio.ProjectPath;
        return rig;
    }
}
