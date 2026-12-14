using System.IO.Compression;
using System.Text;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Services.Parsing.GuitarPro;

/// <summary>
///     A note tied into a second note that slides out unpitched (<c>7 ⌒ (7) \</c>, #1346). Guitar Pro holds
///     the note and slides off only at the end, so the import keeps two sounds: the held first half linked into
///     the second half, and the second half carrying the slide-out. Merging them put the slide on the first
///     attack and lost the hold. Checked through both importers (GP4/GP5 binary and gpif), single notes and
///     chords. A slide-out written on BOTH halves still merges into one sound.
/// </summary>
public sealed class GpTiedSlideOutImportTests
{
    private const int Fret = 7;

    // GP4 spells "slide out downwards" as the value 3, GP5 as the bit 0x04.
    private static int SlideOutDown(string version) => version.StartsWith('5') ? 4 : 3;

    private static string Describe(IGuitarSound s) =>
        $"s{s.StringIndex} f{s.Fret} sus{s.Sustain} link={s.LinkNext} slide={s.SlideTo} unpitched={s.UnpitchedSlide}";

    private static void AssertHeldThenSlidOff(IGuitarSound held, IGuitarSound tail)
    {
        var both = $"{Describe(held)} | {Describe(tail)}";
        Assert.True(held.LinkNext, $"the held half must link into the slide-out: {both}");
        Assert.True(held.SlideTo is null && !held.UnpitchedSlide, $"the held half must not slide: {both}");
        Assert.True(tail.UnpitchedSlide && tail.SlideTo.HasValue, $"the second half must carry the slide-out: {both}");
    }

    [Theory]
    [InlineData("4.06")]
    [InlineData("5.10")]
    public void LegacyTiedNote_SlidingOutOnItsSecondHalf_StaysTwoLinkedSounds(string version)
    {
        var bars = new[]
        {
            new FxMeasure().AddVoice(FxBeat.Chord(0, new FxNote(3, Fret)),
                FxBeat.Chord(0, new FxNote(3, Fret, Tied: true, Slide: SlideOutDown(version))), FxBeat.RestBeat(-1))
        };

        var level = ImportLegacy(LegacyGpFixtureBuilder.WriteFile(version, bars));

        var notes = level.Notes.Where(n => n.Fret == Fret).OrderBy(n => n.Position).ToList();
        Assert.True(notes.Count == 2, string.Join(" | ", level.Notes.Select(Describe)));
        AssertHeldThenSlidOff(notes[0], notes[1]);
    }

    [Theory]
    [InlineData("4.06")]
    [InlineData("5.10")]
    public void LegacyTiedChord_SlidingOutOnItsSecondHalf_StaysTwoLinkedChords(string version)
    {
        var slide = SlideOutDown(version);
        var bars = new[]
        {
            new FxMeasure().AddVoice(FxBeat.Chord(0, new FxNote(2, Fret), new FxNote(3, Fret)),
                FxBeat.Chord(0, new FxNote(2, Fret, Tied: true, Slide: slide), new FxNote(3, Fret, Tied: true, Slide: slide)),
                FxBeat.RestBeat(-1))
        };

        var level = ImportLegacy(LegacyGpFixtureBuilder.WriteFile(version, bars));

        var chords = level.Chords.OrderBy(c => c.Position).ToList();
        Assert.True(chords.Count == 2, $"expected two linked chords, got {chords.Count} chords and {level.Notes.Count} notes");
        foreach (var held in chords[0].ChordNotes)
            AssertHeldThenSlidOff(held, chords[1].ChordNotes.Single(n => n.StringIndex == held.StringIndex));
    }

    [Theory]
    [InlineData("4.06")]
    [InlineData("5.10")]
    public void LegacyTiedNote_SlidingOutOnBothHalves_StaysOneSound(string version)
    {
        var slide = SlideOutDown(version);
        var bars = new[]
        {
            new FxMeasure().AddVoice(FxBeat.Chord(0, new FxNote(3, Fret, Slide: slide)),
                FxBeat.Chord(0, new FxNote(3, Fret, Tied: true, Slide: slide)), FxBeat.RestBeat(-1))
        };

        var level = ImportLegacy(LegacyGpFixtureBuilder.WriteFile(version, bars));

        var note = Assert.Single(level.Notes, n => n.Fret == Fret);
        Assert.True(note.UnpitchedSlide, Describe(note));
        Assert.Equal(new FractionalPosition(2), note.Sustain);
    }

    [Fact]
    public void GpifTiedNote_SlidingOutOnItsSecondHalf_StaysTwoLinkedSounds()
    {
        var level = ImportGpif(Score(chord: false));

        var notes = level.Notes.Where(n => n.Fret == Fret).OrderBy(n => n.Position).ToList();
        Assert.True(notes.Count == 2, string.Join(" | ", level.Notes.Select(Describe)));
        AssertHeldThenSlidOff(notes[0], notes[1]);
    }

    [Fact]
    public void GpifTiedChord_SlidingOutOnItsSecondHalf_StaysTwoLinkedChords()
    {
        var level = ImportGpif(Score(chord: true));

        var chords = level.Chords.OrderBy(c => c.Position).ToList();
        Assert.True(chords.Count == 2, $"expected two linked chords, got {chords.Count} chords and {level.Notes.Count} notes");
        foreach (var held in chords[0].ChordNotes)
            AssertHeldThenSlidOff(held, chords[1].ChordNotes.Single(n => n.StringIndex == held.StringIndex));
    }

    private static string Note(int id, int gpString, bool origin) => $"""
        <Note id="{id}"><Tie origin="{(origin ? "true" : "false")}" destination="{(origin ? "false" : "true")}" /><Properties>
          <Property name="String"><String>{gpString}</String></Property>
          <Property name="Fret"><Fret>{Fret}</Fret></Property>
          {(origin ? "" : """<Property name="Slide"><Flags>4</Flags></Property>""")}
        </Properties></Note>
        """;

    /// <summary>Beat 0 strikes the tie origin, beat 1 holds it and slides out downwards (GP flag 4).
    /// With <paramref name="chord" /> both beats do the same on a second string.</summary>
    private static string Score(bool chord)
    {
        var first = chord ? "0 2" : "0";
        var second = chord ? "1 3" : "1";
        var extra = chord ? Note(2, 3, true) + Note(3, 3, false) : "";
        return $"""
            <GPIF>
              <Score><Title>Tied slide-out fixture</Title></Score>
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
              {Note(0, 2, true)}
              {Note(1, 2, false)}
              {extra}
              </Notes>
            </GPIF>
            """;
    }

    private static ChartLevel ImportGpif(string gpif)
    {
        var path = Path.Combine(Path.GetTempPath(), $"dotcharter-gptiedslideout-{Guid.NewGuid():N}.gp");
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

    private static ChartLevel ImportLegacy(string path)
    {
        try
        {
            var importer = new GpImporter(TestChordNaming.Policy);
            var tracks = importer.GetAvailableTracks(path);
            var result = importer.ImportTracksWithMetadata(path, tracks.Select(t => t.Id).ToList());
            return Assert.Single(Assert.Single(result.Arrangements).Levels);
        }
        finally
        {
            BestEffortDelete.File(path);
        }
    }
}
