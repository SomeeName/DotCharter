using System.Xml.Linq;
using DotCharter.Services.Export.Rocksmith;
using DotCharter.Services.Parsing.Xml.Song;

namespace DotCharter.Tests.Services.Export;

/// <summary>
///     Rocksmith files store the difficulty ladder SPARSE (a level carries only
///     the phrases whose max reaches it); the chart stores it DENSE (every level
///     is the whole song), so the hardest level is the whole song at its
///     hardest. <see cref="RsLevelLadder" /> converts on import and back on
///     export (#323). These pin both directions and the round trip.
/// </summary>
public sealed class RsLevelLadderTests
{
    [Fact]
    public void EmptyXmlLadder_RefusesTheBucketProductBeforeAllocatingIt()
    {
        var doc = new XDocument(new XElement("song",
            new XElement("ebeats", new XElement("ebeat", new XAttribute("time", 0), new XAttribute("measure", 0)),
                new XElement("ebeat", new XAttribute("time", 0.5), new XAttribute("measure", -1))),
            new XElement("phrases", new XElement("phrase", new XAttribute("name", "riff"), new XAttribute("maxDifficulty", 0))),
            new XElement("phraseIterations", Enumerable.Range(0, 1024).Select(i =>
                new XElement("phraseIteration", new XAttribute("time", i * 0.5), new XAttribute("phraseId", 0)))),
            new XElement("levels", Enumerable.Range(0, 1024).Select(i =>
                new XElement("level", new XAttribute("difficulty", i))))));
        Assert.InRange(doc.ToString(SaveOptions.DisableFormatting).Length, 1, 128 * 1024);

        Assert.Throws<InvalidDataException>(() => new RsXmlSongReader().ReadDocument(doc, "hostile.xml"));
    }

    // COUNT (max 0) @0, riff (max 2) @4 and @8, outro (max 1) @12.
    private static ChartProject SparseProject()
    {
        var project = new ChartProject();
        project.Chart.SongName = "Ladder";
        for (var i = 0; i < 16; i++)
            project.Beats.Add(new BeatMarker { Time = i * 500, Bpm = 120, IsMeasure = i % 4 == 0 });

        var arr = new Arrangement { ArrangementType = ArrangementType.Lead, StringCount = 6 };
        for (var s = 0; s < 6; s++) arr.TuningPitches.Add(new TuningOffset(0));
        arr.Phrases.AddRange(["COUNT", "riff", "outro"]);
        arr.PhraseInfos["COUNT"] = new PhraseInfo(0, false);
        arr.PhraseInfos["riff"] = new PhraseInfo(2, false);
        arr.PhraseInfos["outro"] = new PhraseInfo(1, false);
        arr.PhraseIterations.Add(new PhraseIteration(new FractionalPosition(0), 0));
        arr.PhraseIterations.Add(new PhraseIteration(new FractionalPosition(4), 1));
        arr.PhraseIterations.Add(new PhraseIteration(new FractionalPosition(8), 1));
        arr.PhraseIterations.Add(new PhraseIteration(new FractionalPosition(12), 2));

        var template = new ChordTemplate { Id = 0, Name = "A5" };
        template.Frets[4] = 0;
        template.Frets[3] = 2;
        arr.ChordTemplates.Add(template);

        var level0 = new ChartLevel { DifficultyIndex = 0 };
        foreach (var beat in new[] { 1, 5, 9, 13 }) level0.Notes.Add(Note(beat, 1));
        foreach (var beat in new[] { 0, 4, 8, 12 }) level0.Anchors.Add(new FretAnchor(new FractionalPosition(beat), 1));

        var level1 = new ChartLevel { DifficultyIndex = 1 };
        foreach (var beat in new[] { 5, 6, 9, 10, 13 }) level1.Notes.Add(Note(beat, 2));
        level1.Chords.Add(new Chord
        {
            Position = new FractionalPosition(14),
            TemplateId = 0,
            ChordNotes =
            [
                new ChordNote { StringIndex = 3, Fret = 2 },
                new ChordNote { StringIndex = 4, Fret = 0 }
            ]
        });
        level1.HandShapes.Add(new HandShape
        {
            Position = new FractionalPosition(14),
            EndPosition = new FractionalPosition(15),
            TemplateId = 0,
            Name = "A5"
        });
        foreach (var beat in new[] { 4, 8, 12 }) level1.Anchors.Add(new FretAnchor(new FractionalPosition(beat), 2));

        var level2 = new ChartLevel { DifficultyIndex = 2 };
        foreach (var beat in new[] { 5, 6, 7, 9, 10, 11 }) level2.Notes.Add(Note(beat, 3));
        foreach (var beat in new[] { 4, 8 }) level2.Anchors.Add(new FretAnchor(new FractionalPosition(beat), 3));

        arr.Levels.Add(level0);
        arr.Levels.Add(level1);
        arr.Levels.Add(level2);
        project.Arrangements.Add(arr);
        return project;
    }

    private static GuitarNote Note(int beat, int fret) =>
        new() { Position = new FractionalPosition(beat), Fret = fret, StringIndex = 0 };

    private static int Sounds(ChartLevel level) => level.Notes.Count + level.Chords.Count;

    [Fact]
    public void Import_enforces_one_clone_budget_across_levels_and_entity_kinds()
    {
        var arr = SparseProject().Arrangements[0];

        Assert.Throws<InvalidDataException>(() => RsLevelLadder.FillInheritedPhrases(arr, maxClonedEntities: 7));
    }

    [Fact]
    public void Import_counts_chord_notes_inside_each_clone()
    {
        var arr = new Arrangement();
        arr.Phrases.Add("riff");
        arr.PhraseInfos["riff"] = new PhraseInfo(0, false);
        arr.PhraseIterations.Add(new PhraseIteration(FractionalPosition.Zero, 0));
        var source = new ChartLevel { DifficultyIndex = 0 };
        source.Chords.Add(new Chord { ChordNotes = [new ChordNote(), new ChordNote()] });
        arr.Levels.Add(source);
        arr.Levels.Add(new ChartLevel { DifficultyIndex = 1 });

        Assert.Throws<InvalidDataException>(() => RsLevelLadder.FillInheritedPhrases(arr, maxClonedEntities: 2));
        Assert.Empty(arr.Levels[1].Chords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Import_counts_bends_inside_notes_and_chords(bool chord)
    {
        var arr = new Arrangement();
        arr.Phrases.Add("riff");
        arr.PhraseInfos["riff"] = new PhraseInfo(0, false);
        arr.PhraseIterations.Add(new PhraseIteration(FractionalPosition.Zero, 0));
        var source = new ChartLevel { DifficultyIndex = 0 };
        if (chord)
            source.Chords.Add(new Chord { ChordNotes = [new ChordNote { BendValues = [new BendValue()] }] });
        else
            source.Notes.Add(new GuitarNote { BendValues = [new BendValue(), new BendValue()] });
        arr.Levels.Add(source);
        arr.Levels.Add(new ChartLevel { DifficultyIndex = 1 });

        Assert.Throws<InvalidDataException>(() => RsLevelLadder.FillInheritedPhrases(arr, maxClonedEntities: 2));
        Assert.Empty(arr.Levels[1].Notes);
        Assert.Empty(arr.Levels[1].Chords);
    }

    [Fact]
    public void Import_at_the_clone_budget_still_fills_every_inherited_phrase()
    {
        var arr = SparseProject().Arrangements[0];

        Assert.Equal(8, RsLevelLadder.FillInheritedPhrases(arr, maxClonedEntities: 10));
        Assert.Equal(0, RsLevelLadder.FillInheritedPhrases(arr, maxClonedEntities: 0));
        Assert.Single(arr.Levels[2].Chords);
    }

    [Fact]
    public void Import_fills_each_level_above_a_phrases_max_with_that_phrases_max_level()
    {
        var arr = SparseProject().Arrangements[0];

        var copied = RsLevelLadder.FillInheritedPhrases(arr);

        // Level 1 gains COUNT from level 0 (one note + one anchor). Level 2 gains
        // COUNT from level 0 and the outro from level 1 (one note, the chord, its
        // hand shape and its anchor).
        Assert.Equal(2 + 2 + 4, copied);
        Assert.Equal([1, 2, 2, 2, 2, 2], arr.Levels[1].Notes.Select(n => n.Fret));
        Assert.Equal([1, 3, 3, 3, 3, 3, 3, 2], arr.Levels[2].Notes.Select(n => n.Fret));
        Assert.Single(arr.Levels[2].Chords);
        Assert.Single(arr.Levels[2].HandShapes);
        Assert.Equal([1, 3, 3, 2], arr.Levels[2].Anchors.Select(a => a.Fret));

        // The hardest level is now the whole song at its hardest.
        Assert.Same(arr.Levels[2], ChartLevels.Hardest(arr));
        Assert.Equal(0, RsLevelLadder.FillInheritedPhrases(arr)); // already dense: nothing to fill
    }

    [Fact]
    public void Export_takes_the_copies_back_out_and_keeps_every_authored_max()
    {
        var sparse = SparseProject().Arrangements[0];
        var original = sparse.Levels.Select(l => l.Notes.Concat<object>(l.Chords).Concat(l.Anchors)
            .Concat(l.HandShapes).ToList()).ToList();

        RsLevelLadder.FillInheritedPhrases(sparse);
        var export = RsLevelLadder.ForExport(sparse);

        for (var i = 0; i < original.Count; i++)
        {
            var level = export.Levels[i];
            var written = level.Notes.Concat<object>(level.Chords).Concat(level.Anchors).Concat(level.HandShapes)
                .ToList();
            // The SAME instances the file had — the copies are what was dropped.
            Assert.Equal(original[i].Count, written.Count);
            Assert.All(written, item => Assert.Contains(item, original[i]));
        }

        Assert.Equal(0, export.ShippedMaxDifficulty["COUNT"]);
        Assert.Equal(1, export.ShippedMaxDifficulty["outro"]);
        Assert.False(export.ShippedMaxDifficulty.ContainsKey("riff")); // already at the top
    }

    /// <summary>A charter who edits a phrase on the hardest level, above the
    /// phrase's authored max, must see that edit in the game: the phrase ships
    /// with its max raised, and every level up to it keeps its content (a level
    /// left empty below the max would be a silent phrase in game).</summary>
    [Fact]
    public void An_edit_above_a_phrases_max_raises_it_and_keeps_every_level_up_to_it()
    {
        var arr = SparseProject().Arrangements[0];
        RsLevelLadder.FillInheritedPhrases(arr);

        arr.Levels[2].Notes.Single(n => n.Position == new FractionalPosition(13)).Fret = 5;
        var export = RsLevelLadder.ForExport(arr);

        Assert.Equal(2, export.ShippedMaxDifficulty["outro"]);
        // Level 2 ships the riff and the (edited) outro; COUNT, unedited, stays out.
        Assert.Equal(6 + 2, Sounds(export.Levels[2]));
        Assert.Contains(export.Levels[2].Notes, n => n.Fret == 5);
        Assert.Contains(export.Levels[2].Chords, c => c.Position == new FractionalPosition(14));
        // COUNT was not edited: still left out above its max.
        Assert.DoesNotContain(export.Levels[2].Notes, n => n.Fret == 1);
    }

    [Fact]
    public void A_sparse_chart_a_generated_ladder_and_a_single_level_export_unchanged()
    {
        var sparse = SparseProject().Arrangements[0];
        Assert.Equal(sparse.Levels, RsLevelLadder.ForExport(sparse).Levels); // same instances

        var generated = SparseProject().Arrangements[0];
        foreach (var info in generated.PhraseInfos.Values) info.MaxDifficulty = 2;
        RsLevelLadder.FillInheritedPhrases(generated);
        Assert.Equal(generated.Levels, RsLevelLadder.ForExport(generated).Levels);

        var single = SparseProject().Arrangements[0];
        single.Levels.RemoveAt(2);
        single.Levels.RemoveAt(1);
        Assert.Equal(0, RsLevelLadder.FillInheritedPhrases(single));
        Assert.Equal(single.Levels, RsLevelLadder.ForExport(single).Levels);
    }

    /// <summary>The RS-XML path end to end: a sparse file read (filled) and
    /// written again says exactly what it said — every level, every phrase max.</summary>
    [Fact]
    public void An_rs_xml_ladder_survives_read_and_write_unchanged()
    {
        var writer = new RsXmlSongWriter();
        var first = writer.Write(SparseProject());

        var imported = new RsXmlSongReader().ReadDocument(first, "ladder.xml");
        var arr = imported.Arrangements[0];
        Assert.Equal(3, arr.Levels.Count);
        Assert.Equal(1 + 6 + 2, Sounds(ChartLevels.Hardest(arr)!)); // whole song on top

        var second = writer.Write(imported);

        Assert.Equal(Element(first, "levels"), Element(second, "levels"));
        Assert.Equal(Element(first, "phrases"), Element(second, "phrases"));
    }

    // 27 levels: the riff at beat 4 as each test lays it out, and a COUNT note at beat 1 on level 0.
    private static ChartProject StoredMaxProject(int riffMax, Func<int, int> riffNotes, bool chordOnLevel0 = false)
    {
        var project = SparseProject();
        var arr = project.Arrangements[0];
        arr.Levels.Clear();
        arr.PhraseInfos["riff"].MaxDifficulty = riffMax;
        arr.PhraseInfos["outro"].MaxDifficulty = 0;
        arr.PhraseIterations.RemoveAt(2);
        for (var j = 0; j < 27; j++)
        {
            var level = new ChartLevel { DifficultyIndex = j };
            if (j == 0) level.Notes.Add(Note(1, 1));
            for (var i = 0; i < riffNotes(j); i++) level.Notes.Add(Note(4 + i, j + 1));
            if (riffNotes(j) > 0) level.Anchors.Add(new FretAnchor(new FractionalPosition(4), j + 1));
            if (j == 0 && chordOnLevel0)
            {
                level.Chords.Add(new Chord
                {
                    Position = new FractionalPosition(11),
                    TemplateId = 0,
                    ChordNotes = [new ChordNote { StringIndex = 3, Fret = 2 }, new ChordNote { StringIndex = 4, Fret = 0 }]
                });
            }

            arr.Levels.Add(level);
        }

        return project;
    }

    private static List<int> RiffFrets(ChartLevel level) =>
        [.. level.Notes.Where(n => n.Position >= new FractionalPosition(4)).Select(n => n.Fret)];

    private static int RiffAnchor(ChartLevel level) =>
        Assert.Single(level.Anchors, a => a.Position >= new FractionalPosition(4)).Fret;

    // Level 0 thin, a real ladder to level 18, nothing above.
    private static int LadderTo18(int level) => level > 18 ? 0 : 1 + level / 3;

    [Fact]
    public void Import_fills_from_the_level_really_played_when_the_stored_max_is_a_false_zero()
    {
        var arr = StoredMaxProject(0, LadderTo18).Arrangements[0];

        RsLevelLadder.FillInheritedPhrases(arr);

        foreach (var level in arr.Levels.Skip(18))
        {
            Assert.Equal(Enumerable.Repeat(19, 7), RiffFrets(level));
            Assert.Equal(19, RiffAnchor(level));
        }

        Assert.Equal(0, arr.PhraseInfos["riff"].MaxDifficulty); // kept as imported
        Assert.Equal(0, RsLevelLadder.FillInheritedPhrases(arr));
        Assert.True(new LevelSquashService().TrySquash(arr));
        Assert.Equal(Enumerable.Repeat(19, 7), RiffFrets(Assert.Single(arr.Levels)));
    }

    /// <summary>The thin levels have notes but no chord: filling only the chord from level 0
    /// would give a level that mixes two difficulties and has the most sounds of all.</summary>
    [Fact]
    public void Import_keeps_a_full_level_0_under_a_thin_ladder_and_mixes_no_levels()
    {
        var arr = StoredMaxProject(0, static j => j == 0 ? 6 : j > 18 ? 0 : 1 + j / 3 % 6, chordOnLevel0: true).Arrangements[0];

        RsLevelLadder.FillInheritedPhrases(arr);

        Assert.All(arr.Levels.Skip(1).Take(18), level => Assert.Empty(level.Chords));
        Assert.All(arr.Levels.Skip(19), level => Assert.Single(level.Chords));
        Assert.Equal(0, RsLevelLadder.FillInheritedPhrases(arr));
        Assert.True(new LevelSquashService().TrySquash(arr));
        var merged = Assert.Single(arr.Levels);
        Assert.Equal(Enumerable.Repeat(1, 6), RiffFrets(merged));
        Assert.Single(merged.Chords);
    }

    [Fact]
    public void Import_fills_a_phrase_that_really_stops_at_level_5_from_level_5()
    {
        var arr = StoredMaxProject(5, static j => j > 5 ? 0 : 1 + j).Arrangements[0];

        // Levels 6 to 26 gain six notes and an anchor; levels 1 to 26 gain the COUNT note.
        Assert.Equal(21 * 7 + 26, RsLevelLadder.FillInheritedPhrases(arr));

        for (var j = 0; j < 27; j++)
        {
            var from = Math.Min(j, 5);
            Assert.Equal(Enumerable.Repeat(from + 1, from + 1), RiffFrets(arr.Levels[j]));
            Assert.Equal(from + 1, RiffAnchor(arr.Levels[j]));
        }
    }

    [Fact]
    public void Import_fills_a_silent_phrase_with_the_hand_position_of_its_stored_level()
    {
        var arr = StoredMaxProject(0, LadderTo18).Arrangements[0];
        arr.PhraseIterations.Add(new PhraseIteration(new FractionalPosition(14), 1));
        arr.Levels[0].Anchors.Add(new FretAnchor(new FractionalPosition(14), 7));

        RsLevelLadder.FillInheritedPhrases(arr);

        Assert.All(arr.Levels, level => Assert.Equal(7, level.Anchors[^1].Fret));
    }

    [Fact]
    public void An_rs_xml_with_false_zero_maxima_keeps_its_hardest_level_through_read_and_write()
    {
        var writer = new RsXmlSongWriter();
        var first = writer.Write(StoredMaxProject(0, LadderTo18));
        var honest = Element(first, "phrases");
        foreach (var phrase in first.Root!.Element("phrases")!.Elements()) phrase.SetAttributeValue("maxDifficulty", 0);

        var imported = new RsXmlSongReader().ReadDocument(first, "ladder.xml");
        var second = writer.Write(imported);

        Assert.Equal(Enumerable.Repeat(19, 7), RiffFrets(ChartLevels.Hardest(imported.Arrangements[0])!));
        Assert.Equal(Element(first, "levels"), Element(second, "levels"));
        Assert.Equal(honest, Element(second, "phrases"));
    }

    private static string Element(XDocument doc, string name) => doc.Root!.Element(name)!.ToString();
}
