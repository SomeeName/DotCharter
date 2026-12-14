using System.Xml.Linq;
using DotCharter.Core.Linking;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Export.Charter;
using DotCharter.Services.Export.Sng;
using DotCharter.Services.Export.Sng.Model;
using DotCharter.Services.Parsing.Eof;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Services.Parsing.Xml.Song;
using DotCharter.Tests.Core.Linking;
using DotCharter.Tests.Services.Audio.ChartSynth;
using DotCharter.Tone.Audio.ChartSynth;
using DotCharter.UI.ViewModels.Editor.Inspector;
using JuceSharp;

namespace DotCharter.Tests.Services.Editing;

/// <summary>
///     #1424: a pick scrape is a mark of its own on notes and chord strings. It is saved, copied, compared for linking,
///     written by the Inspector and MCP, and only a Rocksmith-bound file (RS XML, SNG, EOF, the Charter companion)
///     spells it the way the charting convention does: tap, tremolo, an unpitched slide and ignore, with no
///     fret-hand mute (<see cref="RocksmithMarks" />). The Guitar Pro import is <c>GpPickScrapeImportTests</c>.
/// </summary>
public sealed class PickScrapeMarkTests
{
    [Fact]
    public void RocksmithMarks_SpellTheScrape_AsAnIgnoredTappedTremoloUnpitchedSlide_WithoutAMute()
    {
        var note = new GuitarNote { Fret = 24, SlideTo = 12, UnpitchedSlide = true, PickScrape = true, Mute = MuteType.Full };

        var rs = RocksmithMarks.ForRocksmith(note);

        Assert.NotSame(note, rs);
        Assert.Equal(HopoType.Tap, rs.Hopo);
        Assert.True(rs.Tremolo);
        Assert.True(rs.UnpitchedSlide);
        Assert.Equal(12, rs.SlideTo);
        Assert.True(rs.Ignore);
        Assert.Equal(MuteType.None, rs.Mute);
        // The chart itself keeps the mark and nothing else.
        Assert.Equal(HopoType.None, note.Hopo);
        Assert.False(note.Tremolo);
        Assert.False(note.Ignore);
        Assert.Equal(MuteType.Full, note.Mute);

        var plain = new GuitarNote { Fret = 5 };
        Assert.Same(plain, RocksmithMarks.ForRocksmith(plain));
    }

    [Theory]
    [InlineData(24, 12)]
    [InlineData(12, 24)]
    [InlineData(5, 17)]
    public void AHandSetMarkWithNoLanding_TravelsAnOctave_TowardTheMiddleOfTheNeck(int fret, int landing)
    {
        var rs = RocksmithMarks.ForRocksmith(new GuitarNote { Fret = fret, PickScrape = true });

        Assert.Equal(landing, rs.SlideTo);
        Assert.True(rs.UnpitchedSlide);
    }

    [Fact]
    public void AChord_IsIgnoredWhole_OnlyWhenEveryStringScrapes()
    {
        var all = Chord((0, true), (1, true));
        var some = Chord((0, true), (1, false));

        Assert.True(RocksmithMarks.ForRocksmith(all).Ignore);
        Assert.False(RocksmithMarks.ForRocksmith(some).Ignore);
        Assert.True(RocksmithMarks.ForRocksmith(some).ChordNotes[0].Ignore);
        Assert.False(RocksmithMarks.ForRocksmith(some).ChordNotes[1].Ignore);
        Assert.False(all.Ignore);
        Assert.All(all.ChordNotes, n => Assert.False(n.Tremolo));
    }

    [Fact]
    public void TheRsXml_WritesTheConventionsAttributes()
    {
        var note = Assert.Single(new RsXmlSongWriter().Write(OneOfEach()).Descendants("level").First().Descendants("note"),
            n => n.Attribute("fret")?.Value == "24");

        Assert.Equal("1", note.Attribute("tap")?.Value);
        Assert.Equal("1", note.Attribute("tremolo")?.Value);
        Assert.Equal("1", note.Attribute("ignore")?.Value);
        Assert.Equal("12", note.Attribute("slideUnpitchTo")?.Value);
        Assert.NotEqual("1", note.Attribute("mute")?.Value);
    }

    [Fact]
    public void TheSng_WritesTheSameMask()
    {
        var project = OneOfEach();
        var sng = SngFromDomainMapper.BuildInstrumental(project.Arrangements[0], project.Beats, 30_000).Sng;

        var scrape = Assert.Single(sng.Levels[0].Notes, n => (n.Mask & RsNoteMask.Ignore) != 0);
        const uint convention = RsNoteMask.Tap | RsNoteMask.Tremolo | RsNoteMask.UnpitchedSlide;
        Assert.Equal(convention, scrape.Mask & convention);
        Assert.Equal(0u, scrape.Mask & RsNoteMask.Mute);
    }

    [Fact]
    public void TheEof_GetsTheConvention_AndReadsBackAsIt()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dc-pickscrape-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var project = OneOfEach();
            project.AudioFileName = "song.wav";
            var path = Path.Combine(dir, "p.eof");
            File.WriteAllBytes(path, EofExporter.Export(project).Bytes);
            var importer = new EofImporter();
            var back = importer.ImportTracks(path, importer.GetAvailableTracks(path).Select(t => t.Id).ToList()).First();

            var scrape = Assert.Single(back.Levels[0].Notes, n => n.Fret == 24);
            Assert.Equal(HopoType.Tap, scrape.Hopo);
            Assert.True(scrape.Tremolo);
            Assert.True(scrape.Ignore);
            Assert.Equal(MuteType.None, scrape.Mute);
            Assert.False(scrape.PickScrape);
            Assert.True(project.Arrangements[0].Levels[0].Notes[0].PickScrape);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void TheCharterCompanion_GetsTheConvention_NotTheMark()
    {
        var doc = CharterRscpProjection.Build(OneOfEach(), out var dropped);

        Assert.Empty(doc.Descendants().Attributes("pickScrape"));
        Assert.DoesNotContain(dropped.Counts.Keys, k => k.Contains("pickScrape", StringComparison.Ordinal));
        var note = Assert.Single(doc.Descendants("soundNote"), n => n.Attribute("fret")?.Value == "24");
        Assert.Equal("T", note.Attribute("tremolo")?.Value);
        Assert.Equal("T", note.Attribute("ignore")?.Value);
    }

    [Fact]
    public void TheProjectFile_KeepsTheMark_AndAnOlderFileWithoutItStillLoads()
    {
        var doc = new XDocument();
        new RscpWriter().WriteDocument(doc, OneOfEach());

        var level = Load(doc).Arrangements[0].Levels[0];
        Assert.True(level.Notes[0].PickScrape);
        Assert.False(level.Notes[0].Tremolo);
        Assert.True(level.Chords[0].ChordNotes[0].PickScrape);
        Assert.False(level.Chords[0].ChordNotes[1].PickScrape);

        foreach (var attribute in doc.Descendants().Attributes("pickScrape").ToList()) attribute.Remove();
        var older = Load(doc).Arrangements[0].Levels[0];
        Assert.False(older.Notes[0].PickScrape);
        Assert.All(older.Chords[0].ChordNotes, n => Assert.False(n.PickScrape));
    }

    [Fact]
    public void ACopy_KeepsTheMark_AndLinkingReadsItAsDifferentMusic()
    {
        var copy = ChartProjectCloner.Clone(OneOfEach()).Arrangements[0].Levels[0];
        Assert.True(copy.Notes[0].PickScrape);
        Assert.True(copy.Chords[0].ChordNotes[0].PickScrape);

        var beats = LinkFixture.Beats(2, seed: null);
        var arrangement = new Arrangement { StringCount = 6 };
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        level.Notes.Add(LinkFixture.Note(LinkFixture.At(0, 1), 2, 5, 0.5));
        var plain = new MeasureContentIndex(arrangement, level, beats).KeyFor(0);
        level.Notes[0].PickScrape = true;
        Assert.NotEqual(plain, new MeasureContentIndex(arrangement, level, beats).KeyFor(0));
    }

    [Fact]
    public void TheArrangementProperties_CountTheScrape_AsRocksmithGetsIt()
    {
        var arrangement = OneOfEach().Arrangements[0];

        var derived = ArrangementPropertiesDeriver.Derive(arrangement);

        Assert.Equal(1, derived.Tremolo);
        Assert.Equal(1, derived.Tapping);
        Assert.Equal(1, derived.UnpitchedSlides);
        Assert.Equal(0, derived.FretHandMutes);
    }

    [Fact]
    public void TheInspector_StagesTheMark_OnANoteAndOneChordString_AndResetClearsIt()
    {
        var onNote = new StagedKey(TechniqueField.PickScrape);
        var onString = new StagedKey(TechniqueField.PickScrape, 1);
        Assert.True(StagedTechnique.Accepts(onNote, chord: false));
        Assert.True(StagedTechnique.Accepts(onString, chord: true));

        var note = new GuitarNote();
        StagedTechnique.NoteWrite([new(onNote, 1)], reset: false)(note);
        Assert.True(note.PickScrape);
        Assert.Equal(1, StagedTechnique.Read(note, onNote, out _));

        var chord = Chord((0, false), (1, false));
        StagedTechnique.ChordWrite([new(onString, 1)], reset: false)(chord);
        Assert.False(chord.ChordNotes[0].PickScrape);
        Assert.True(chord.ChordNotes[1].PickScrape);

        StagedTechnique.NoteWrite([], reset: true)(note);
        StagedTechnique.ChordWrite([], reset: true)(chord);
        Assert.False(note.PickScrape);
        Assert.All(chord.ChordNotes, n => Assert.False(n.PickScrape));
    }

    [Fact]
    public void TheSelectionPage_ReadsAndWritesTheMark_OnNotesAndEveryChordString()
    {
        var note = new GuitarNote { PickScrape = true };
        var mixed = Chord((0, true), (1, false));
        Assert.True(StagedBulk.Read(note, BulkFlag.PickScrape));
        Assert.Null(StagedBulk.Read(mixed, BulkFlag.PickScrape));
        Assert.False(StagedBulk.Read(new GuitarNote { PassOtherNotes = true }, BulkFlag.PickScrape));

        var draft = new BulkDraft { Flags = new Dictionary<BulkFlag, bool> { [BulkFlag.PickScrape] = true } };
        StagedBulk.ChordWrite(draft, 0, StringEditMask.Empty)(mixed);
        Assert.All(mixed.ChordNotes, n => Assert.True(n.PickScrape));
    }

    [Fact]
    public void AnMcpSet_WritesAndClearsTheMark()
    {
        var note = new GuitarNote { Fret = 24 };
        NoteTechniqueWriter.Write(note, FractionalPosition.Zero, new NoteTechniques(PickScrape: true));
        Assert.True(note.PickScrape);
        Assert.False(note.Tremolo);
        NoteTechniqueWriter.Write(note, FractionalPosition.Zero, new NoteTechniques(PickScrape: false));
        Assert.False(note.PickScrape);
    }

    [Fact]
    public void TheSynth_PlaysTheScrapeAsAMutedTremoloSlide_AndTheFingerprintSeesTheMark()
    {
        var note = ChartNoteEventBuilderTests.Note(10, 0, 24);
        var plain = Assert.Single(Build(note).Notes);
        note.PickScrape = true;
        var scrape = Assert.Single(Build(note).Notes);

        const JuceChartNoteFlags noise = JuceChartNoteFlags.FretHandMute | JuceChartNoteFlags.Tremolo | JuceChartNoteFlags.UnpitchedSlide;
        Assert.Equal(JuceChartNoteFlags.None, plain.Flags & noise);
        Assert.Equal(noise, scrape.Flags & noise);
        Assert.Equal(12f, scrape.SlideToFret);

        var beats = ChartNoteEventBuilderTests.Beats();
        note.PickScrape = false;
        var before = ChartNoteEventBuilder.Fingerprint(new Arrangement(), [note], [], beats, null, 120);
        note.PickScrape = true;
        Assert.NotEqual(before, ChartNoteEventBuilder.Fingerprint(new Arrangement(), [note], [], beats, null, 120));
    }

    [Fact]
    public void AProjectSavedBeforeTheMark_StillExportsItsScrapesToGuitarProAsPickSlides()
    {
        var oldStyle = new GuitarNote
        {
            Fret = 24, SlideTo = 12, UnpitchedSlide = true, Hopo = HopoType.Tap, Tremolo = true, Ignore = true
        };

        Assert.True(GpPickScrape.IsScrape(oldStyle));
        Assert.False(GpPickScrape.IsScrape(new GuitarNote { Fret = 24, SlideTo = 12, UnpitchedSlide = true }));
    }

    private static ChartNoteUpload Build(GuitarNote note)
        => ChartNoteEventBuilder.Build(new Arrangement(), [note], [], ChartNoteEventBuilderTests.Beats(), null, 120);

    private static Chord Chord(params (int String, bool Scrape)[] strings)
    {
        var chord = new Chord { Position = new FractionalPosition(2), SplitIntoNotes = true };
        foreach (var (s, scrape) in strings)
            chord.ChordNotes.Add(new ChordNote { StringIndex = s, Fret = 24, SlideTo = 12, UnpitchedSlide = true, PickScrape = scrape });
        return chord;
    }

    /// <summary>A scrape note from 24 down to 12, and a two-string chord whose first string scrapes.</summary>
    private static ChartProject OneOfEach()
    {
        var project = new ChartProject();
        for (var i = 0; i < 8; i++)
            project.Beats.Add(new BeatMarker { Time = i * 500.0, Bpm = 120, BeatsInMeasure = 4, NoteDenominator = 4, IsMeasure = i % 4 == 0 });
        var arrangement = new Arrangement { Name = "Lead", StringCount = 6 };
        var level = new ChartLevel();
        level.Notes.Add(new GuitarNote
        {
            Position = new FractionalPosition(1), StringIndex = 2, Fret = 24, SlideTo = 12, UnpitchedSlide = true,
            Sustain = new FractionalPosition(0, new Fraction(1, 2)), PickScrape = true
        });
        var chord = new Chord { Position = new FractionalPosition(2) };
        chord.ChordNotes.Add(new ChordNote { StringIndex = 0, Fret = 3, PickScrape = true });
        chord.ChordNotes.Add(new ChordNote { StringIndex = 1, Fret = 5 });
        level.Chords.Add(chord);
        arrangement.Levels.Add(level);
        project.Arrangements.Add(arrangement);
        return project;
    }

    private static ChartProject Load(XDocument doc)
    {
        var loaded = new ChartProject();
        for (var i = 0; i < 8; i++) loaded.Beats.Add(new BeatMarker { Time = i * 500.0, Bpm = 120, IsMeasure = i % 4 == 0 });
        new RscpArrangementParser().ParseArrangements(doc, loaded);
        return loaded;
    }
}
