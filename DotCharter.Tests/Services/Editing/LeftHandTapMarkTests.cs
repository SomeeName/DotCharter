using System.Xml.Linq;
using DotCharter.Core.Linking;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Export.Charter;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Services.Parsing.Xml.Song;
using DotCharter.Tests.Core.Linking;
using DotCharter.Tests.Services.Audio.ChartSynth;
using DotCharter.Tests.Services.Editing.Highway;
using DotCharter.Tone.Audio.ChartSynth;
using DotCharter.UI.ViewModels.Editor.Inspector;
using JuceSharp;

namespace DotCharter.Tests.Services.Editing;

/// <summary>
///     #1425: a left-hand tap is a mark of its own on notes and chord strings. It is saved, copied, compared for
///     linking, written by the editor's toggle, the Inspector and MCP, and only Rocksmith-bound output turns it into a
///     hammer-on (<see cref="RocksmithMarks.Hopo" />), the form the reference charts use. The Guitar Pro side (import,
///     export) is <c>GpLeftHandTapImportTests</c>.
/// </summary>
public sealed class LeftHandTapMarkTests
{
    [Fact]
    public void RocksmithMarks_SpellALeftHandTapAsAHammerOn_AndKeepAnyHopoTheSoundAlreadyHas()
    {
        Assert.Equal(HopoType.HammerOn, RocksmithMarks.Hopo(new GuitarNote { LeftHandTap = true }));
        Assert.Equal(HopoType.HammerOn, RocksmithMarks.Hopo(new ChordNote { LeftHandTap = true }));
        Assert.Equal(HopoType.None, RocksmithMarks.Hopo(new GuitarNote()));
        Assert.Equal(HopoType.PullOff, RocksmithMarks.Hopo(new GuitarNote { LeftHandTap = true, Hopo = HopoType.PullOff }));
        Assert.Equal(HopoType.Tap, RocksmithMarks.Hopo(new GuitarNote { Hopo = HopoType.Tap }));
    }

    /// <summary>The Rocksmith XML of a marked chart is exactly the XML of the same chart with each mark written as a
    /// hammer-on, on single notes and chord strings alike.</summary>
    [Fact]
    public void TheRocksmithXml_IsTheChartWithEveryLeftHandTapWrittenAsAHammerOn()
    {
        var marked = OneOfEach();
        var asHammerOns = ChartProjectCloner.Clone(marked);
        foreach (var sound in Sounds(asHammerOns))
        {
            if (!sound.LeftHandTap) continue;
            sound.LeftHandTap = false;
            sound.Hopo = HopoType.HammerOn;
        }

        var xml = RocksmithXml(marked);
        Assert.Equal(2, xml.Descendants().Count(e => e.Attribute("hammerOn")?.Value == "1"));
        Assert.Equal(RocksmithXml(asHammerOns).ToString(), xml.ToString());
    }

    [Fact]
    public void TheToggle_FlipsANotesMark_AsOneUndoStep_AndLeavesTheHopoAlone()
    {
        var h = new ChordKeyboardMutationTests.Harness();
        var note = h.AddNote(2, 1, 5);
        h.Selection.SelectedNotes.Add(note);

        h.Service.ToggleSelectedLeftHandTap();

        Assert.True(note.LeftHandTap);
        Assert.Equal(HopoType.None, note.Hopo);
        h.History.Undo();
        Assert.False(note.LeftHandTap);
    }

    [Fact]
    public void TheToggle_OnAChord_MarksItsStrings()
    {
        var h = new ChordKeyboardMutationTests.Harness();
        var chord = h.AddChord(2, templateId: -1, (0, 3), (1, 5));
        h.Selection.SelectedChords.Add(chord);

        h.Service.ToggleSelectedLeftHandTap();

        Assert.All(chord.ChordNotes, n => Assert.True(n.LeftHandTap));
    }

    [Fact]
    public void TheInspectorsTechniquePage_StagesTheMark_PerString_AndResetClearsIt()
    {
        var onNote = new StagedKey(TechniqueField.LeftHandTap);
        var onString = new StagedKey(TechniqueField.LeftHandTap, 1);
        Assert.True(StagedTechnique.Accepts(onNote, chord: false));
        Assert.True(StagedTechnique.Accepts(onString, chord: true));

        var note = new GuitarNote();
        StagedTechnique.NoteWrite([new(onNote, 1)], reset: false)(note);
        Assert.True(note.LeftHandTap);
        Assert.Equal(1, StagedTechnique.Read(note, onNote, out _));

        StagedTechnique.NoteWrite([], reset: true)(note);
        Assert.False(note.LeftHandTap);
    }

    [Fact]
    public void TheSelectionPage_ReadsAndWritesTheMark_OnNotesAndChordStrings()
    {
        var note = new GuitarNote { LeftHandTap = true };
        var chord = new Chord();
        chord.ChordNotes.Add(new ChordNote { StringIndex = 0, Fret = 3, LeftHandTap = true });
        chord.ChordNotes.Add(new ChordNote { StringIndex = 1, Fret = 5 });

        Assert.True(StagedBulk.Read(note, BulkFlag.LeftHandTap));
        Assert.Null(StagedBulk.Read(chord, BulkFlag.LeftHandTap));
    }

    [Fact]
    public void AnMcpSet_WritesAndClearsTheMark()
    {
        var note = new GuitarNote();
        NoteTechniqueWriter.Write(note, FractionalPosition.Zero, new NoteTechniques(LeftHandTap: true));
        Assert.True(note.LeftHandTap);
        Assert.Equal(HopoType.None, note.Hopo);
        NoteTechniqueWriter.Write(note, FractionalPosition.Zero, new NoteTechniques(LeftHandTap: false));
        Assert.False(note.LeftHandTap);
    }

    [Fact]
    public void TheProjectFile_KeepsTheMark_AndAnOlderFileWithoutItStillLoads()
    {
        var doc = new XDocument();
        new RscpWriter().WriteDocument(doc, OneOfEach());

        var level = Load(doc).Arrangements[0].Levels[0];
        Assert.True(level.Notes[0].LeftHandTap);
        Assert.Equal(HopoType.None, level.Notes[0].Hopo);
        Assert.True(level.Chords[0].ChordNotes[0].LeftHandTap);
        Assert.False(level.Chords[0].ChordNotes[1].LeftHandTap);

        foreach (var attribute in doc.Descendants().Attributes("leftHandTap").ToList()) attribute.Remove();
        var older = Load(doc).Arrangements[0].Levels[0];
        Assert.False(older.Notes[0].LeftHandTap);
        Assert.All(older.Chords[0].ChordNotes, n => Assert.False(n.LeftHandTap));
    }

    [Fact]
    public void ACopy_KeepsTheMark()
    {
        var copy = ChartProjectCloner.Clone(OneOfEach()).Arrangements[0].Levels[0];

        Assert.True(copy.Notes[0].LeftHandTap);
        Assert.True(copy.Chords[0].ChordNotes[0].LeftHandTap);
    }

    [Fact]
    public void TheCharterCompanion_GetsTheHammerOnRocksmithGets_NotADroppedAttribute()
    {
        var doc = new XDocument();
        new RscpWriter().WriteDocument(doc, OneOfEach());

        var dropped = CharterRscpProjection.Project(doc);

        Assert.Empty(doc.Descendants().Attributes("leftHandTap"));
        Assert.DoesNotContain(dropped.Counts.Keys, k => k.Contains("leftHandTap", StringComparison.Ordinal));
        Assert.Equal("HAMMER_ON", doc.Descendants("soundNote").Single().Attribute("hopo")?.Value);
        Assert.Equal("HAMMER_ON", doc.Descendants("chordNote").First().Attribute("hopo")?.Value);
    }

    [Fact]
    public void Linking_ReadsALeftHandTapMeasure_AsDifferentMusic()
    {
        var beats = LinkFixture.Beats(2, seed: null);
        var arrangement = new Arrangement { StringCount = 6 };
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        level.Notes.Add(LinkFixture.Note(LinkFixture.At(0, 1), 2, 5, 0.5));
        var plain = new MeasureContentIndex(arrangement, level, beats).KeyFor(0);

        level.Notes[0].LeftHandTap = true;
        var marked = new MeasureContentIndex(arrangement, level, beats).KeyFor(0);

        Assert.NotEqual(plain, marked);
    }

    /// <summary>The preview synth plays the mark as the hammer-on it sounds like, and toggling it re-uploads.</summary>
    [Fact]
    public void TheSynth_PlaysTheMarkAsAHammerOn_AndTheToggleChangesTheFingerprint()
    {
        var note = ChartNoteEventBuilderTests.Note(10, 0, 3);
        var beats = ChartNoteEventBuilderTests.Beats();
        long Fp() => ChartNoteEventBuilder.Fingerprint(new Arrangement(), [note], [], beats, null, 120);

        var before = Fp();
        note.LeftHandTap = true;

        Assert.NotEqual(before, Fp());
        var built = Assert.Single(ChartNoteEventBuilder.Build(new Arrangement(), [note], [], beats, null, 120).Notes);
        Assert.True(built.Flags.HasFlag(JuceChartNoteFlags.HammerOn), built.Flags.ToString());
    }

    /// <summary>A left-hand-tapped note, and a chord whose first string is tapped.</summary>
    private static ChartProject OneOfEach()
    {
        var project = new ChartProject();
        for (var i = 0; i < 8; i++) project.Beats.Add(new BeatMarker { Time = i * 500.0, Bpm = 120, IsMeasure = i % 4 == 0 });
        var arrangement = new Arrangement { Name = "Lead", StringCount = 6 };
        var level = new ChartLevel();
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(1), StringIndex = 2, Fret = 5, LeftHandTap = true });
        var chord = new Chord { Position = new FractionalPosition(2) };
        chord.ChordNotes.Add(new ChordNote { StringIndex = 0, Fret = 3, LeftHandTap = true });
        chord.ChordNotes.Add(new ChordNote { StringIndex = 1, Fret = 5 });
        level.Chords.Add(chord);
        arrangement.Levels.Add(level);
        project.Arrangements.Add(arrangement);
        return project;
    }

    private static IEnumerable<IGuitarSound> Sounds(ChartProject project) =>
        project.Arrangements[0].Levels.SelectMany(l => l.Notes.Cast<IGuitarSound>().Concat(l.Chords.SelectMany(c => c.ChordNotes)));

    private static XDocument RocksmithXml(ChartProject project)
    {
        var xml = new RsXmlSongWriter().Write(project);
        xml.Root!.Element("lastConversionDateTime")?.Remove();
        return xml;
    }

    private static ChartProject Load(XDocument doc)
    {
        var loaded = new ChartProject();
        for (var i = 0; i < 8; i++) loaded.Beats.Add(new BeatMarker { Time = i * 500.0, Bpm = 120, IsMeasure = i % 4 == 0 });
        new RscpArrangementParser().ParseArrangements(doc, loaded);
        return loaded;
    }
}
