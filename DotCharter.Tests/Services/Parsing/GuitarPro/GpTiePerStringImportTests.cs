using System.IO.Compression;
using System.Text;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Services.Parsing.GuitarPro;

/// <summary>
///     A note added over a ringing chord, with the chord AND the new note tied
///     into the next bar. Guitar Pro writes the added beat as the chord's
///     strings again (tie destinations) plus the new note, then a beat in the
///     next bar that ties all four strings. Each tie has to continue the note on
///     its OWN string at that note's own time: the chord keeps its start, the
///     added note keeps its beat, and nothing pulls the added note back into the
///     chord.
/// </summary>
public sealed class GpTiePerStringImportTests
{
    private static string WriteGpFile(string gpif)
    {
        var path = Path.Combine(Path.GetTempPath(), $"dotcharter-gptie-{Guid.NewGuid():N}.gp");
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        var entry = zip.CreateEntry("Content/score.gpif");
        using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
        writer.Write(gpif);
        return path;
    }

    private static string Note(int id, int stringIndex, int fret, bool origin, bool destination)
    {
        var tie = origin || destination
            ? $"""<Tie origin="{(origin ? "true" : "false")}" destination="{(destination ? "true" : "false")}" />"""
            : "";
        return $"""
            <Note id="{id}">{tie}<Properties>
              <Property name="String"><String>{stringIndex}</String></Property>
              <Property name="Fret"><Fret>{fret}</Fret></Property>
            </Properties></Note>
            """;
    }

    /// <summary>
    ///     Bar 1: a dotted-half chord 3-5-5 on strings 2-3-4, then on beat 4 the
    ///     chord's strings tied again plus fret 7 on string 5, all tied on. Bar 2:
    ///     a half note tying all four strings, then a fresh half-note chord 5-7-8.
    /// </summary>
    private static string Score()
    {
        var notes =
            Note(0, 2, 3, origin: true, destination: false) +
            Note(1, 3, 5, origin: true, destination: false) +
            Note(2, 4, 5, origin: true, destination: false) +
            Note(3, 5, 7, origin: true, destination: false) +
            Note(4, 4, 5, origin: true, destination: true) +
            Note(5, 3, 5, origin: true, destination: true) +
            Note(6, 2, 3, origin: true, destination: true) +
            Note(7, 5, 7, origin: false, destination: true) +
            Note(8, 4, 5, origin: false, destination: true) +
            Note(9, 3, 5, origin: false, destination: true) +
            Note(10, 2, 3, origin: false, destination: true) +
            Note(11, 4, 8, origin: false, destination: false) +
            Note(12, 3, 7, origin: false, destination: false) +
            Note(13, 2, 5, origin: false, destination: false);
        return $"""
            <GPIF>
              <Score><Title>Tie per string fixture</Title></Score>
              <MasterTrack><Tracks>0</Tracks></MasterTrack>
              <Tracks>
                <Track id="0">
                  <Name>Lead</Name>
                  <Staves><Staff><Properties>
                    <Property name="Tuning"><Pitches>40 45 50 55 59 64</Pitches></Property>
                  </Properties></Staff></Staves>
                </Track>
              </Tracks>
              <MasterBars>
                <MasterBar><Time>4/4</Time><Bars>0</Bars></MasterBar>
                <MasterBar><Time>4/4</Time><Bars>1</Bars></MasterBar>
              </MasterBars>
              <Bars>
                <Bar id="0"><Voices>0 -1 -1 -1</Voices></Bar>
                <Bar id="1"><Voices>1 -1 -1 -1</Voices></Bar>
              </Bars>
              <Voices>
                <Voice id="0"><Beats>0 1</Beats></Voice>
                <Voice id="1"><Beats>2 3</Beats></Voice>
              </Voices>
              <Beats>
                <Beat id="0"><Rhythm ref="0" /><Notes>0 1 2</Notes></Beat>
                <Beat id="1"><Rhythm ref="1" /><Notes>3 4 5 6</Notes></Beat>
                <Beat id="2"><Rhythm ref="2" /><Notes>7 8 9 10</Notes></Beat>
                <Beat id="3"><Rhythm ref="2" /><Notes>11 12 13</Notes></Beat>
              </Beats>
              <Rhythms>
                <Rhythm id="0"><NoteValue>Half</NoteValue><AugmentationDot count="1" /></Rhythm>
                <Rhythm id="1"><NoteValue>Quarter</NoteValue></Rhythm>
                <Rhythm id="2"><NoteValue>Half</NoteValue></Rhythm>
              </Rhythms>
              <Notes>{notes}</Notes>
            </GPIF>
            """;
    }

    private static Arrangement Import()
    {
        var path = WriteGpFile(Score());
        try
        {
            var result = new GpImporter(TestChordNaming.Policy).ImportTracksWithMetadata(path, [0]);
            return Assert.Single(result.Arrangements);
        }
        finally
        {
            BestEffortDelete.File(path);
        }
    }

    private static readonly FractionalPosition BarOne = new(0);
    private static readonly FractionalPosition BeatFour = new(3);
    private static readonly FractionalPosition BarTwoChord = new(6);

    [Fact]
    public void TheChordKeepsItsStart_AndTheAddedNoteKeepsItsBeat()
    {
        var level = Import().Levels[^1];

        var held = Assert.Single(level.Chords, c => c.Position == BarOne);
        Assert.Equal(new Dictionary<int, int> { [2] = 3, [3] = 5, [4] = 5 },
            held.ChordNotes.ToDictionary(n => n.StringIndex, n => n.Fret));
        // Nothing at the start of the first bar has fret 7.
        Assert.DoesNotContain(level.Notes, n => n.Position == BarOne);

        // Fret 7 is its own single note on beat 4, and nothing else is struck there.
        var added = Assert.Single(level.Notes);
        Assert.Equal((BeatFour, 5, 7), (added.Position, added.StringIndex, added.Fret));
        Assert.DoesNotContain(level.Chords, c => c.Position == BeatFour);

        var next = Assert.Single(level.Chords, c => c.Position == BarTwoChord);
        Assert.Equal(new Dictionary<int, int> { [2] = 5, [3] = 7, [4] = 8 },
            next.ChordNotes.ToDictionary(n => n.StringIndex, n => n.Fret));
        Assert.Equal(2, level.Chords.Count);
    }

    [Fact]
    public void EveryTieExtendsTheNoteOnItsOwnString()
    {
        var level = Import().Levels[^1];

        // The added note rings through its tie into the second bar, up to the
        // spacing gap before the next chord (6 minus 1/16 of a beat).
        var added = Assert.Single(level.Notes);
        Assert.Equal(new FractionalPosition(2, new Fraction(15, 16)), added.Sustain);
        Assert.False(added.LinkNext);

        // Chords are strikes; their hand shape carries the length, as for every imported chord.
        Assert.All(level.Chords.SelectMany(c => c.ChordNotes), n => Assert.Equal(FractionalPosition.Zero, n.Sustain));
        Assert.All(level.Chords.SelectMany(c => c.ChordNotes), n => Assert.False(n.LinkNext));
    }

    [Fact]
    public void OneHandShapeHoldsTheChordAndTheAddedNote_WithTheAddedStringAsAGhost()
    {
        var arr = Import();
        var level = arr.Levels[^1];

        var shape = Assert.Single(level.HandShapes, h => h.Position == BarOne);
        // The chord and the added note are held until the tie ends in the second bar.
        Assert.Equal(new FractionalPosition(5, new Fraction(15, 16)), shape.EndPosition);
        var grip = arr.ChordTemplates.Single(t => t.Id == shape.TemplateId);
        Assert.Equal(new Dictionary<int, int> { [2] = 3, [3] = 5, [4] = 5, [5] = 7 }, grip.Frets);
        Assert.Equal(new Dictionary<int, int> { [2] = 1, [3] = 2, [4] = 3, [5] = 4 }, grip.Fingers);
        // Only the added string is a ghost: held by the hand, not struck with the chord.
        Assert.Equal(ChordTemplate.GhostBit(5), shape.GetGhostMask(grip));

        var nextShape = Assert.Single(level.HandShapes, h => h.Position == BarTwoChord);
        Assert.Equal(0, nextShape.GetGhostMask(arr.ChordTemplates.Single(t => t.Id == nextShape.TemplateId)));
        Assert.Equal(2, level.HandShapes.Count);
    }
}
