using System.Xml.Linq;
using DotCharter.Services.Parsing.GuitarPro;

namespace DotCharter.Tests.Services.Parsing.GuitarPro;

/// <summary>
///     #1476: Guitar Pro marks an accelerando or ritardando as a tempo automation with <c>&lt;Linear&gt;true&lt;/Linear&gt;</c>:
///     the tempo glides from that point to the next one. The glide is linear over the music (quarter notes), and each
///     beat plays at the tempo where it starts. A point without the flag still steps.
/// </summary>
public sealed class GpLinearTempoTests
{
    [Fact]
    public void A_linear_point_glides_beat_by_beat_to_the_next_point()
    {
        var beats = Build(Score(("0", "0", "100", true), ("1", "0", "140", false)));

        Assert.Equal(8, beats.Count);
        Assert.Equal([100, 110, 120, 130, 140, 140, 140, 140], beats.Select(b => Math.Round(b.Bpm, 6)));
        var expected = 0.0;
        foreach (var bpm in new[] { 100.0, 110, 120, 130 }) expected += 60000.0 / bpm;
        Assert.Equal(expected, beats[4].Time, 6);
    }

    /// <summary>#1477: the bar start times across a ramp that spans two bars (100 to 140 BPM over eight quarter notes).</summary>
    [Fact]
    public void The_bars_of_a_two_bar_ramp_start_where_the_glide_puts_them()
    {
        var beats = Build(Score(3, ("0", "0", "100", true), ("2", "0", "140", false)));

        var barStarts = beats.Where(b => b.IsMeasure).Select(b => b.Time).ToList();
        Assert.Equal(3, barStarts.Count);
        Assert.Equal(0, barStarts[0], 6);
        Assert.Equal(600 + 60000.0 / 105 + 60000.0 / 110 + 60000.0 / 115, barStarts[1], 6);
        var secondBar = 60000.0 / 120 + 60000.0 / 125 + 60000.0 / 130 + 60000.0 / 135;
        Assert.Equal(barStarts[1] + secondBar, barStarts[2], 6);
        Assert.Equal(140, beats[8].Bpm);
    }

    [Fact]
    public void A_point_without_the_flag_still_steps()
    {
        var beats = Build(Score(("0", "0", "100", false), ("1", "0", "140", false)));

        Assert.Equal([100, 100, 100, 100, 140, 140, 140, 140], beats.Select(b => b.Bpm));
        Assert.Equal(2400, beats[4].Time, 6);
    }

    [Fact]
    public void A_glide_that_starts_mid_bar_keeps_the_beats_before_it()
    {
        var beats = Build(Score(("0", "0", "90", false), ("0", "0.5", "100", true), ("1", "0", "140", false)));

        Assert.Equal([90, 90, 100, 120, 140], beats.Take(5).Select(b => Math.Round(b.Bpm, 6)));
    }

    [Fact]
    public void A_linear_last_point_has_nothing_to_glide_to()
    {
        var beats = Build(Score(("0", "0", "100", false), ("1", "0", "140", true)));

        Assert.All(beats.Skip(4), b => Assert.Equal(140, b.Bpm));
    }

    [Fact]
    public void The_parser_reads_the_flag()
    {
        var meta = new GpImportMetadata();
        GpMetadataParser.Populate(Score(("0", "0", "100", true), ("1", "0", "140", false)), meta);

        Assert.Equal([true, false], meta.TempoPoints.Select(p => p.IsLinear));
    }

    private static List<BeatMarker> Build(XDocument gpif)
    {
        var meta = new GpImportMetadata();
        GpMetadataParser.Populate(gpif, meta);
        return GpBeatMapBuilder.Build(meta, GpBeatMapBuilder.InitialBpm(meta, 120), 0);
    }

    /// <summary>Two 4/4 bars and the given tempo automations (bar, position, BPM, linear).</summary>
    private static XDocument Score(params (string Bar, string Position, string Bpm, bool Linear)[] points) => Score(2, points);

    /// <summary><paramref name="barCount" /> 4/4 bars and the given tempo automations (bar, position, BPM, linear).</summary>
    private static XDocument Score(int barCount, params (string Bar, string Position, string Bpm, bool Linear)[] points)
    {
        var masterBars = string.Concat(Enumerable.Range(0, barCount)
            .Select(i => $"<MasterBar><Time>4/4</Time><Bars>{i}</Bars></MasterBar>"));
        var automations = string.Concat(points.Select(p =>
            $"<Automation><Type>Tempo</Type><Linear>{(p.Linear ? "true" : "false")}</Linear><Bar>{p.Bar}</Bar>" +
            $"<Position>{p.Position}</Position><Visible>true</Visible><Value>{p.Bpm} 2</Value></Automation>"));
        return XDocument.Parse($"""
                                <GPIF>
                                  <MasterTrack><Automations>{automations}</Automations></MasterTrack>
                                  <MasterBars>{masterBars}</MasterBars>
                                </GPIF>
                                """);
    }
}
