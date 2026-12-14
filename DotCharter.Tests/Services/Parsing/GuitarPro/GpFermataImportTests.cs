using System.Xml.Linq;
using DotCharter.Services.Parsing.GuitarPro;

namespace DotCharter.Tests.Services.Parsing.GuitarPro;

/// <summary>
///     Guitar Pro holds a beat with a fermata on playback (its audio track follows the fermata too), so the import
///     stretches that beat in the beat map by the fermata's length and the beats after it shift. The beat is marked, so the
///     beat strip can show the sign.
/// </summary>
public sealed class GpFermataImportTests
{
    [Fact]
    public void The_parser_reads_a_fermata_with_its_type_offset_and_length()
    {
        var meta = Parse(Score(("1", "Long", "2/1", "1.5")));

        var fermata = Assert.Single(meta.Fermatas);
        Assert.Equal(1, fermata.BarIndex);
        Assert.Equal("Long", fermata.Type);
        Assert.Equal(2, fermata.OffsetQuarters);
        Assert.Equal(1.5, fermata.Length);
    }

    [Fact]
    public void A_fermata_holds_its_beat_and_the_later_beats_shift()
    {
        var beats = GpBeatMapBuilder.Build(Parse(Score(("0", "Medium", "2/1", "0.5"))), 120, 0);

        // 120 BPM: 500 ms a beat. The third beat is held half as long again (750 ms).
        Assert.Equal([0, 500, 1000, 1750, 2250, 2750], beats.Take(6).Select(b => Math.Round(b.Time, 6)));
        Assert.Equal([false, false, true, false], beats.Take(4).Select(b => b.HasFermata));
        Assert.Equal(80, beats[2].Bpm, 6);
        Assert.Equal(120, beats[3].Bpm, 6);
    }

    [Theory]
    [InlineData("Short", 0.25)]
    [InlineData("Medium", 0.5)]
    [InlineData("Long", 1.0)]
    public void A_fermata_without_a_length_takes_its_type_hold(string type, double share)
    {
        var beats = GpBeatMapBuilder.Build(Parse(Score(("0", type, "0/1", ""))), 120, 0);

        Assert.Equal(500 * (1 + share), beats[1].Time, 6);
    }

    [Fact]
    public void A_fermata_between_beats_holds_the_beat_it_falls_in()
    {
        var beats = GpBeatMapBuilder.Build(Parse(Score(("0", "Medium", "3/2", "1"))), 120, 0);

        Assert.True(beats[1].HasFermata);
        Assert.Equal(1500, beats[2].Time, 6); // the second beat lasts twice as long
    }

    private static GpImportMetadata Parse(XDocument gpif)
    {
        var meta = new GpImportMetadata();
        GpMetadataParser.Populate(gpif, meta);
        return meta;
    }

    /// <summary>Two 4/4 bars at 120 BPM with the given fermatas (bar, type, offset, length).</summary>
    private static XDocument Score(params (string Bar, string Type, string Offset, string Length)[] fermatas)
    {
        var masterBars = string.Concat(Enumerable.Range(0, 2).Select(i =>
        {
            var own = string.Concat(fermatas.Where(f => f.Bar == i.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Select(f => $"<Fermata><Type>{f.Type}</Type><Offset>{f.Offset}</Offset>" +
                             (f.Length.Length > 0 ? $"<Length>{f.Length}</Length>" : "") + "</Fermata>"));
            return $"<MasterBar><Time>4/4</Time><Bars>{i}</Bars>{(own.Length > 0 ? $"<Fermatas>{own}</Fermatas>" : "")}</MasterBar>";
        }));
        return XDocument.Parse($"""
                                <GPIF>
                                  <MasterTrack><Automations><Automation><Type>Tempo</Type><Bar>0</Bar><Position>0</Position><Value>120 2</Value></Automation></Automations></MasterTrack>
                                  <MasterBars>{masterBars}</MasterBars>
                                </GPIF>
                                """);
    }
}
