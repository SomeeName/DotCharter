using DotCharter.Analysis.Features;

namespace DotCharter.Tests.Analysis;

/// <summary>
///     The rhythm check against the drum stem: a chart that plays the drums' pattern agrees fully, and a bar whose rhythm
///     was copied from another section is the section's worst bar, with the bar whose drums it fits named.
/// </summary>
public sealed class StemRhythmCheckTests
{
    private const double BarMs = 2000;

    /// <summary>Verse bars: kick on 1 and 3, snare on 2 and 4 (ms into the bar).</summary>
    internal static readonly double[] VerseKicks = [0, 1000];

    internal static readonly double[] VerseSnares = [500, 1500];

    /// <summary>Chorus bars: kick on 1, 2+ and 3+, snare on 2 and 4.</summary>
    internal static readonly double[] ChorusKicks = [0, 750, 1250];

    internal static readonly double[] ChorusSnares = [500, 1500];

    [Fact]
    public void A_chart_on_the_drums_agrees_fully()
    {
        var (bars, hits) = Song();
        var attacks = hits.Select(h => h.TimeMs).ToList();

        var sections = StemRhythmCheck.Check(bars, attacks, hits, 60);

        Assert.Equal(2, sections.Count);
        Assert.All(sections, s => Assert.Equal(1.0, s.Agreement));
        Assert.All(sections, s => Assert.Empty(s.WorstBars));
        Assert.All(sections, s => Assert.Null(s.Better));
    }

    [Fact]
    public void A_bar_copied_from_another_section_is_flagged_with_the_bar_it_fits()
    {
        var (bars, hits) = Song();
        // Measure 7 (in the chorus) plays the verse's rhythm, a little late as played rhythms are.
        var attacks = hits.Where(h => h.TimeMs is < 6 * BarMs or >= 7 * BarMs).Select(h => h.TimeMs)
            .Concat(VerseKicks.Concat(VerseSnares).Select(ms => 6 * BarMs + ms + 15)).Order().ToList();

        var sections = StemRhythmCheck.Check(bars, attacks, hits, 60);

        Assert.Equal(1.0, sections[0].Agreement);
        var chorus = sections[1];
        var worst = Assert.Single(chorus.WorstBars);
        Assert.Equal(7, worst.Measure);
        Assert.InRange(worst.Agreement!.Value, 0.6, 0.7);
        Assert.Equal(0, worst.Better!.Section);
        Assert.Equal(1.0, worst.Better.Agreement);
        Assert.Null(chorus.Better); // one bar out of four does not make the whole section fit the verse better
    }

    [Fact]
    public void A_section_copied_whole_from_another_fits_that_section_better()
    {
        var (bars, hits) = Song();
        var verse = hits.Where(h => h.TimeMs < 4 * BarMs).Select(h => h.TimeMs).ToList();
        var attacks = verse.Concat(verse.Select(ms => ms + 4 * BarMs)).ToList();

        var sections = StemRhythmCheck.Check(bars, attacks, hits, 60);

        Assert.Equal(0, sections[1].Better!.Section);
        Assert.Equal(1, sections[1].Better!.Measure);
        Assert.Equal(StemRhythmCheck.MaxWorstBars, sections[1].WorstBars.Count);
    }

    /// <summary>Four verse bars then four chorus bars of 2 s, with their drum hits.</summary>
    internal static (List<StemRhythmBar> Bars, List<DrumHit> Hits) Song()
    {
        var bars = Enumerable.Range(0, 8).Select(i => new StemRhythmBar(i + 1, i < 4 ? 0 : 1, i * BarMs, (i + 1) * BarMs)).ToList();
        var hits = new List<DrumHit>();
        for (var i = 0; i < 8; i++)
        {
            var (kicks, snares) = i < 4 ? (VerseKicks, VerseSnares) : (ChorusKicks, ChorusSnares);
            hits.AddRange(kicks.Select(ms => new DrumHit(i * BarMs + ms, DrumHitKind.Kick, 1f)));
            hits.AddRange(snares.Select(ms => new DrumHit(i * BarMs + ms, DrumHitKind.Snare, 1f)));
        }

        hits.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));
        return (bars, hits);
    }
}
