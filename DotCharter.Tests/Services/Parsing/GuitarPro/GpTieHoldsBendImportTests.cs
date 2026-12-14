using System.IO.Compression;
using System.Text;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Services.Parsing.GuitarPro;

/// <summary>
///     A bend tied into a beat that adds vibrato and writes no bend of its own. The two
///     halves differ in vibrato, so the import keeps them as two linked sounds; Guitar Pro
///     holds the bent pitch across the tie, so the tied sound must start (and stay) at the
///     pitch the bend ended on instead of dropping back to the unbent pitch.
/// </summary>
public sealed class GpTieHoldsBendImportTests
{
    private const int BentString = 2;
    private const int OtherString = 3;
    private const int Fret = 15;

    private static string Bend(int origin, int destination) => $"""
        <Property name="Bended"><Enable /></Property>
        <Property name="BendOriginOffset"><Float>0</Float></Property>
        <Property name="BendOriginValue"><Float>{origin}</Float></Property>
        <Property name="BendMiddleOffset1"><Float>50</Float></Property>
        <Property name="BendMiddleOffset2"><Float>50</Float></Property>
        <Property name="BendMiddleValue"><Float>{(origin + destination) / 2}</Float></Property>
        <Property name="BendDestinationOffset"><Float>100</Float></Property>
        <Property name="BendDestinationValue"><Float>{destination}</Float></Property>
        """;

    private static string Note(int id, int gpString, bool origin, string bend) => $"""
        <Note id="{id}"><Tie origin="{(origin ? "true" : "false")}" destination="{(origin ? "false" : "true")}" />{(origin ? "" : "<Vibrato>Slight</Vibrato>")}<Properties>
          <Property name="String"><String>{gpString}</String></Property>
          <Property name="Fret"><Fret>{Fret}</Fret></Property>
          {bend}
        </Properties></Note>
        """;

    /// <summary>Beat 0 strikes the origin (bent by <paramref name="origin" /> to <paramref name="destination" />
    /// in GP units), beat 1 holds it with vibrato. With <paramref name="chord" /> both beats also tie an
    /// unbent note on a second string, so the pair is a chord.</summary>
    private static string Score(int origin, int destination, bool chord)
    {
        var first = chord ? "0 2" : "0";
        var second = chord ? "1 3" : "1";
        var extra = chord
            ? Note(2, OtherString, true, "") + Note(3, OtherString, false, "")
            : "";
        return $"""
            <GPIF>
              <Score><Title>Tie hold fixture</Title></Score>
              <MasterTrack><Tracks>0</Tracks></MasterTrack>
              <Tracks>
                <Track id="0">
                  <Name>Lead</Name>
                  <Staves><Staff><Properties>
                    <Property name="Tuning"><Pitches>40 45 50 55 59 64</Pitches></Property>
                  </Properties></Staff></Staves>
                </Track>
              </Tracks>
              <MasterBars><MasterBar><Time>4/4</Time><Bars>0</Bars></MasterBar></MasterBars>
              <Bars><Bar id="0"><Voices>0 -1 -1 -1</Voices></Bar></Bars>
              <Voices><Voice id="0"><Beats>0 1 2</Beats></Voice></Voices>
              <Beats>
                <Beat id="0"><Rhythm ref="0" /><Notes>{first}</Notes></Beat>
                <Beat id="1"><Rhythm ref="0" /><Notes>{second}</Notes></Beat>
                <Beat id="2"><Rhythm ref="1" /></Beat>
              </Beats>
              <Rhythms>
                <Rhythm id="0"><NoteValue>Quarter</NoteValue></Rhythm>
                <Rhythm id="1"><NoteValue>Half</NoteValue></Rhythm>
              </Rhythms>
              <Notes>
              {Note(0, BentString, true, Bend(origin, destination))}
              {Note(1, BentString, false, "")}
              {extra}
              </Notes>
            </GPIF>
            """;
    }

    private static ChartLevel Import(string gpif)
    {
        var path = Path.Combine(Path.GetTempPath(), $"dotcharter-gptiehold-{Guid.NewGuid():N}.gp");
        try
        {
            using (var fs = File.Create(path))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(zip.CreateEntry("Content/score.gpif").Open(), Encoding.UTF8))
                writer.Write(gpif);
            var result = new GpImporter(TestChordNaming.Policy).ImportTracksWithMetadata(path, [0]);
            return Assert.Single(result.Arrangements).Levels[^1];
        }
        finally
        {
            BestEffortDelete.File(path);
        }
    }

    private static string Describe(IGuitarSound sound) =>
        $"sus{sound.Sustain} link={sound.LinkNext} vib={sound.Vibrato} bends=[" +
        string.Join(", ", sound.BendValues.Select(b => $"{b.Position}:{b.Step}")) + "]";

    /// <summary>The tied sound holds the bend: a point at its start and one at its end, both at the held step.</summary>
    private static void AssertHolds(IGuitarSound tail, FractionalPosition start, double step)
    {
        var bends = tail.BendValues.OrderBy(b => b.Position).ToList();
        Assert.True(bends.Count == 2, $"the tied sound does not hold the bend: {Describe(tail)}");
        Assert.True(bends[0].Position.CompareTo(start) == 0, Describe(tail));
        Assert.True(bends[1].Position.CompareTo(start + tail.Sustain) == 0, Describe(tail));
        Assert.All(bends, b => Assert.Equal(step, b.Step));
    }

    [Fact]
    public void TiedNoteWithVibrato_HoldsThePitchTheBendEndedOn()
    {
        var level = Import(Score(0, 100, chord: false));
        var notes = level.Notes.Where(n => n.StringIndex == BentString).OrderBy(n => n.Position).ToList();
        Assert.True(notes.Count == 2, string.Join(" | ", notes.Select(Describe)));
        Assert.True(notes[0].LinkNext, Describe(notes[0]));
        Assert.True(notes[1].Vibrato, Describe(notes[1]));
        AssertHolds(notes[1], notes[1].Position, 2.0);
    }

    [Fact]
    public void TiedNoteAfterAReleasedBend_StaysUnbent()
    {
        var level = Import(Score(100, 0, chord: false));
        var notes = level.Notes.Where(n => n.StringIndex == BentString).OrderBy(n => n.Position).ToList();
        Assert.True(notes.Count == 2, string.Join(" | ", notes.Select(Describe)));
        Assert.True(notes[1].BendValues.Count == 0, $"a bend released to zero leaves nothing to hold: {Describe(notes[1])}");
    }

    [Fact]
    public void TiedChordWithVibrato_HoldsTheBentStringOnly()
    {
        var level = Import(Score(0, 100, chord: true));
        var chords = level.Chords.OrderBy(c => c.Position).ToList();
        Assert.True(chords.Count == 2, $"expected the tied chord to stay a second chord, got {chords.Count}");
        var tail = chords[1];
        AssertHolds(tail.ChordNotes.Single(cn => cn.StringIndex == BentString), tail.Position, 2.0);
        var other = tail.ChordNotes.Single(cn => cn.StringIndex == OtherString);
        Assert.True(other.BendValues.Count == 0, $"an unbent string gets no hold: {Describe(other)}");
    }
}
