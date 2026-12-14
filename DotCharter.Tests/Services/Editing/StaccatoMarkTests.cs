using System.Xml.Linq;
using DotCharter.Core.Linking;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Export.Charter;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Tests.Core.Linking;
using DotCharter.Tests.Services.Editing.Highway;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.Tests.Services.Editing;

/// <summary>
///     #1422: staccato is a mark of its own on notes, chord strings and whole chords. It is saved, copied, compared for
///     linking, written by the editor's toggle, the Inspector and MCP, and only a Rocksmith-bound file turns it into an
///     accent (<see cref="RocksmithMarks" />). The Guitar Pro side (import, export, hand shapes, the Rocksmith XML) is
///     <c>GpStaccatoImportTests</c> and <c>GpExporterAccentRoundTripTests</c>.
/// </summary>
public sealed class StaccatoMarkTests
{
    [Fact]
    public void RocksmithMarks_SpellAStaccatoAsAnAccent_AndBothAsOne()
    {
        Assert.True(RocksmithMarks.Accent(new GuitarNote { Staccato = true }));
        Assert.True(RocksmithMarks.Accent(new GuitarNote { Staccato = true, Accent = true }));
        Assert.False(RocksmithMarks.Accent(new GuitarNote()));
        Assert.True(RocksmithMarks.Accent(new ChordNote { Staccato = true }));
        Assert.True(RocksmithMarks.Accent(new Chord { Staccato = true }));
        Assert.False(RocksmithMarks.Accent(new Chord()));
    }

    [Fact]
    public void TheToggle_FlipsANotesMark_AsOneUndoStep_AndLeavesTheAccentAlone()
    {
        var h = new ChordKeyboardMutationTests.Harness();
        var note = h.AddNote(2, 1, 5);
        h.Selection.SelectedNotes.Add(note);

        h.Service.ToggleSelectedStaccato();

        Assert.True(note.Staccato);
        Assert.False(note.Accent);
        h.History.Undo();
        Assert.False(note.Staccato);
    }

    [Fact]
    public void TheToggle_OnAChord_WritesTheWholeChordFlag()
    {
        var h = new ChordKeyboardMutationTests.Harness();
        var chord = h.AddChord(2, templateId: -1, (0, 3), (1, 5));
        h.Selection.SelectedChords.Add(chord);

        h.Service.ToggleSelectedStaccato();

        Assert.True(chord.Staccato);
        Assert.All(chord.ChordNotes, n => Assert.False(n.Staccato));
    }

    [Fact]
    public void TheInspectorsTechniquePage_StagesTheMark_OnANoteAndAWholeChord_AndResetClearsIt()
    {
        var whole = new StagedKey(TechniqueField.Staccato);
        Assert.True(StagedTechnique.Accepts(whole, chord: false));
        Assert.True(StagedTechnique.Accepts(whole, chord: true));
        Assert.False(StagedTechnique.Accepts(new StagedKey(TechniqueField.Staccato, 0), chord: true));

        var note = new GuitarNote();
        StagedTechnique.NoteWrite([new(whole, 1)], reset: false)(note);
        Assert.True(note.Staccato);
        Assert.Equal(1, StagedTechnique.Read(note, whole, out _));

        var chord = new Chord();
        chord.ChordNotes.Add(new ChordNote { Staccato = true });
        StagedTechnique.ChordWrite([new(whole, 1)], reset: false)(chord);
        Assert.True(chord.Staccato);

        StagedTechnique.NoteWrite([], reset: true)(note);
        StagedTechnique.ChordWrite([], reset: true)(chord);
        Assert.False(note.Staccato);
        Assert.False(chord.Staccato);
        Assert.False(chord.ChordNotes[0].Staccato);
    }

    [Fact]
    public void AnMcpSet_WritesAndClearsTheMark()
    {
        var note = new GuitarNote();
        NoteTechniqueWriter.Write(note, FractionalPosition.Zero, new NoteTechniques(Staccato: true));
        Assert.True(note.Staccato);
        Assert.False(note.Accent);
        NoteTechniqueWriter.Write(note, FractionalPosition.Zero, new NoteTechniques(Accent: true));
        Assert.True(note.Staccato);
        NoteTechniqueWriter.Write(note, FractionalPosition.Zero, new NoteTechniques(Staccato: false));
        Assert.False(note.Staccato);
        Assert.True(note.Accent);
    }

    [Fact]
    public void TheProjectFile_KeepsTheMark_AndAnOlderFileWithoutItStillLoads()
    {
        var project = OneOfEach();
        var doc = new XDocument();
        new RscpWriter().WriteDocument(doc, project);

        var level = Load(doc).Arrangements[0].Levels[0];
        Assert.True(level.Notes[0].Staccato);
        Assert.False(level.Notes[0].Accent);
        Assert.True(level.Chords[0].Staccato);
        Assert.True(level.Chords[0].ChordNotes[0].Staccato);
        Assert.False(level.Chords[0].ChordNotes[1].Staccato);

        // A file from before the mark has no staccato attribute anywhere: everything loads unmarked.
        foreach (var attribute in doc.Descendants().Attributes("staccato").ToList()) attribute.Remove();
        var older = Load(doc).Arrangements[0].Levels[0];
        Assert.False(older.Notes[0].Staccato);
        Assert.False(older.Chords[0].Staccato);
        Assert.All(older.Chords[0].ChordNotes, n => Assert.False(n.Staccato));
    }

    [Fact]
    public void ACopy_KeepsTheMark()
    {
        var copy = ChartProjectCloner.Clone(OneOfEach()).Arrangements[0].Levels[0];

        Assert.True(copy.Notes[0].Staccato);
        Assert.True(copy.Chords[0].Staccato);
        Assert.True(copy.Chords[0].ChordNotes[0].Staccato);
    }

    [Fact]
    public void TheCharterCompanion_GetsTheAccentRocksmithGets_NotADroppedAttribute()
    {
        var doc = new XDocument();
        new RscpWriter().WriteDocument(doc, OneOfEach());

        var dropped = CharterRscpProjection.Project(doc);

        Assert.Empty(doc.Descendants().Attributes("staccato"));
        Assert.DoesNotContain(dropped.Counts.Keys, k => k.Contains("staccato", StringComparison.Ordinal));
        Assert.Equal("T", doc.Descendants("soundNote").Single().Attribute("accent")?.Value);
        Assert.Equal("T", doc.Descendants("soundChord").Single().Attribute("accent")?.Value);
    }

    [Fact]
    public void Linking_ReadsAStaccatoMeasure_AsDifferentMusic()
    {
        var beats = LinkFixture.Beats(2, seed: null);
        var arrangement = new Arrangement { StringCount = 6 };
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        level.Notes.Add(LinkFixture.Note(LinkFixture.At(0, 1), 2, 5, 0.5));
        var plain = new MeasureContentIndex(arrangement, level, beats).KeyFor(0);

        level.Notes[0].Staccato = true;
        var marked = new MeasureContentIndex(arrangement, level, beats).KeyFor(0);

        Assert.NotEqual(plain, marked);
    }

    /// <summary>A staccato note, and a chord marked as a whole whose first string is marked too.</summary>
    private static ChartProject OneOfEach()
    {
        var project = new ChartProject();
        for (var i = 0; i < 8; i++) project.Beats.Add(new BeatMarker { Time = i * 500.0, Bpm = 120, IsMeasure = i % 4 == 0 });
        var arrangement = new Arrangement { Name = "Lead", StringCount = 6 };
        var level = new ChartLevel();
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(1), StringIndex = 2, Fret = 5, Staccato = true });
        var chord = new Chord { Position = new FractionalPosition(2), Staccato = true };
        chord.ChordNotes.Add(new ChordNote { StringIndex = 0, Fret = 3, Staccato = true });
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
