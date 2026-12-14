using DotCharter.Tests.Analysis;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     The two per-section stem reads over synthetic stems and a chart of two sections (verse measures 1-4, chorus 5-8):
///     <c>check_stem_rhythm</c> finds the chorus bar whose rhythm was copied from the verse and names the verse bar it
///     fits; <c>get_stem_sound</c> reads a clean verse and a distorted chorus on the guitar stem and places the change at
///     the chorus. Both answer in their documented shape and refuse bad arguments.
/// </summary>
public sealed class McpStemRhythmAndSoundToolTests : IDisposable
{
    private const int Rate = McpAudioFixture.Rate;
    private const double BarMs = 2000;
    private readonly McpAudioFixture _audio = new();

    public void Dispose() => _audio.Dispose();

    [Fact]
    public async Task Check_stem_rhythm_flags_the_bar_copied_from_the_verse()
    {
        await using var rig = await StartAsync();

        var answer = await rig.ReadAsync("check_stem_rhythm", new { arrangement = 0, arrangementName = "Lead" });

        Assert.Equal("drums", answer.GetProperty("stem").GetString());
        // The kick at 0 ms has no frame before it to rise from, so it may go unheard; every other hit is read as its drum.
        Assert.InRange(answer.GetProperty("hits").GetProperty("kicks").GetInt32(), 19, 20);
        Assert.Equal(16, answer.GetProperty("hits").GetProperty("snares").GetInt32());
        var sections = answer.GetProperty("sections").EnumerateArray().ToList();
        Assert.Equal(["verse", "chorus"], sections.Select(s => s.GetProperty("name").GetString()));
        Assert.Equal((1, 4), (sections[0].GetProperty("fromMeasure").GetInt32(), sections[0].GetProperty("toMeasure").GetInt32()));
        Assert.True(sections[0].GetProperty("agreement").GetDouble() >= 0.95, sections[0].ToString());
        Assert.Empty(sections[0].GetProperty("worstBars").EnumerateArray());

        var worst = Assert.Single(sections[1].GetProperty("worstBars").EnumerateArray());
        Assert.True(worst.TryGetProperty("fitsBetter", out var fits), answer.ToString());
        Assert.Equal(7, worst.GetProperty("measure").GetInt32());
        Assert.Equal("verse", fits.GetProperty("section").GetString());
        Assert.False(sections[1].TryGetProperty("fitsBetter", out _)); // one bar in four does not make the chorus fit the verse

        var (bad, error) = await rig.CallAsync("check_stem_rhythm", new { arrangement = 0, arrangementName = "Lead", toleranceMs = 1.0 });
        Assert.True(error, bad);
        Assert.Contains("toleranceMs", bad, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_stem_sound_places_the_change_from_clean_to_distorted_at_the_chorus()
    {
        await using var rig = await StartAsync();

        var answer = await rig.ReadAsync("get_stem_sound", new { arrangement = 0, arrangementName = "Lead" });

        Assert.Equal("guitar", answer.GetProperty("stem").GetString());
        Assert.Equal("section", answer.GetProperty("by").GetString());
        var spans = answer.GetProperty("spans").EnumerateArray().ToList();
        Assert.Equal(["verse", "chorus"], spans.Select(s => s.GetProperty("name").GetString()));
        foreach (var key in new[] { "drive", "brightnessHz", "modulation", "echo", "levelDb" }) Assert.True(spans[0].TryGetProperty(key, out _), key);
        Assert.True(spans[1].GetProperty("drive").GetDouble() > spans[0].GetProperty("drive").GetDouble() + 0.3, answer.ToString());

        var change = Assert.Single(answer.GetProperty("changes").EnumerateArray());
        Assert.Equal("chorus", change.GetProperty("to").GetString());
        Assert.Equal(5, change.GetProperty("toMeasure").GetInt32());
        Assert.Contains("more drive", change.GetProperty("what").EnumerateArray().Select(w => w.GetString()));
        Assert.InRange(change.GetProperty("ms").GetDouble(), 4 * BarMs - 300, 4 * BarMs + 300);

        var phrases = await rig.ReadAsync("get_stem_sound", new { arrangement = 0, arrangementName = "Lead", by = "phrase" });
        Assert.Equal("phrase", phrases.GetProperty("by").GetString());
        var (bad, error) = await rig.CallAsync("get_stem_sound", new { arrangement = 0, arrangementName = "Lead", by = "bar" });
        Assert.True(error, bad);
    }

    // Beats every 500 ms in 4/4 (2 s bars), sections verse at measure 1 and chorus at measure 5. The drum stem plays the
    // verse pattern in measures 1-4 and the chorus pattern in 5-8; the chart's notes sit on every hit except in measure 7,
    // which repeats the verse's rhythm. The guitar stem is clean in the verse and distorted in the chorus.
    private async Task<McpTestRig> StartAsync()
    {
        var fixture = new ChartProposalFixture();
        var level = fixture.Level;
        level.Notes.Clear();
        level.Chords.Clear();
        level.HandShapes.Clear();
        fixture.Arrangement.EventPoints.Clear();
        fixture.Arrangement.EventPoints.Add(new EventPoint { Position = ChartProposalFixture.At(0), Section = "verse", Phrase = "verse" });
        fixture.Arrangement.EventPoints.Add(new EventPoint { Position = ChartProposalFixture.At(16), Section = "chorus", Phrase = "chorus" });

        var (_, hits) = StemRhythmCheckTests.Song();
        var drums = new float[17 * Rate];
        foreach (var h in hits)
        {
            if (h.Kind == DotCharter.Analysis.Features.DrumHitKind.Kick) StemSoundProfileTests.AddKick(drums, h.TimeMs / 1000);
            else StemSoundProfileTests.AddSnare(drums, h.TimeMs / 1000);
        }

        var attacks = hits.Where(h => h.TimeMs is < 6 * BarMs or >= 7 * BarMs).Select(h => h.TimeMs)
            .Concat(StemRhythmCheckTests.VerseKicks.Concat(StemRhythmCheckTests.VerseSnares).Select(ms => 6 * BarMs + ms));
        foreach (var ms in attacks)
        {
            var beat = (int)(ms / 500);
            var position = new FractionalPosition(beat, new Fraction((int)(ms % 500 / 125), 4));
            level.Notes.Add(new GuitarNote { Position = position, StringIndex = 0, Fret = 3 });
        }

        _audio.Write(Path.Combine("stems", "drums.wav"), drums);
        _audio.Write(Path.Combine("stems", "guitar.wav"), StemSoundProfileTests.CleanThenDistorted(8, 8));
        _audio.Write("song.wav", drums);
        fixture.Project.Stems.Add(new Stem { Name = "drums", Path = "stems/drums.wav" });
        fixture.Project.Stems.Add(new Stem { Name = "guitar", Path = "stems/guitar.wav" });
        var rig = await McpTestRig.StartAsync(fixture, tempo: _audio.Sources);
        rig.Chart.ProjectPath = _audio.ProjectPath;
        return rig;
    }
}
