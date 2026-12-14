using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Export.Rocksmith;

namespace DotCharter.Tests.Services.Editing.ChordShapes;

/// <summary>
///     #1282: D113 flags only chords whose repeat an unnamed copy of a named chord shape breaks, and its one-click
///     fix puts each one on the template of the chord before it, in one undo step. A copy on a chord that is no
///     repeat anyway ("Name only the first chord of a hand shape") is intended and left alone, and so is a copy
///     with other fingers.
/// </summary>
public sealed class UnnamedTemplateCopiesTests
{
    private static readonly (int String, int Fret)[] G5 = [(0, 3), (1, 5), (2, 5)];
    private static readonly (int String, int Fret)[] C5 = [(1, 3), (2, 5), (3, 5)];
    private static readonly (int String, int Fret)[] D5 = [(1, 5), (2, 7), (3, 7)];

    private readonly List<BeatMarker> _beats = [.. Enumerable.Range(0, 32).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120 })];

    /// <summary>
    ///     Ids 0 D5, 1 G5, 2 the unnamed G5 copy, 3 C5, 4 an unnamed D5 with other fingers. Hand shape A (beats 1-4)
    ///     on G5: the first chord on G5, the other three on the copy (the second one's repeat is broken). Hand shape
    ///     B (beats 5-6) on C5, C (beats 7-8) on the copy, D (beats 9-10) on the other-fingers D5. Hand shape E
    ///     (beats 11-13) on G5: G5, then a tremolo chord on the copy (no repeat anyway, an intended copy), then a
    ///     repeat of it on the copy.
    /// </summary>
    private static (Arrangement Arrangement, ChartLevel Level) Chart()
    {
        var arrangement = new Arrangement { ArrangementType = ArrangementType.Rhythm, StringCount = 6 };
        for (var s = 0; s < 6; s++) arrangement.TuningPitches.Add(new TuningOffset(0));
        arrangement.ChordTemplates.Add(Template(0, "D5", D5, [1, 3, 4]));
        arrangement.ChordTemplates.Add(Template(1, "G5", G5, [1, 3, 4]));
        arrangement.ChordTemplates.Add(Template(2, "", G5, [1, 3, 4]));
        arrangement.ChordTemplates.Add(Template(3, "C5", C5, [1, 3, 4]));
        arrangement.ChordTemplates.Add(Template(4, "", D5, [1, 3, 3]));
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        Shape(level, 1, 5, 1);
        Strum(level, 1, 1, G5);
        for (var beat = 2; beat <= 4; beat++) Strum(level, beat, 2, G5);
        Shape(level, 5, 7, 3);
        Strum(level, 5, 3, C5);
        Shape(level, 7, 9, 2);
        Strum(level, 7, 2, G5);
        Shape(level, 9, 11, 4);
        Strum(level, 9, 4, D5);
        Shape(level, 11, 14, 1);
        Strum(level, 11, 1, G5);
        Strum(level, 12, 2, G5, tremolo: true);
        Strum(level, 13, 2, G5);
        return (arrangement, level);
    }

    [Fact]
    public void OneFindingPerArrangement_FlagsOnlyTheBrokenRepeat()
    {
        var (arrangement, level) = Chart();

        var finding = Assert.Single(Findings(arrangement), i => i.Type == ArrangementIssueType.UnnamedTemplateCopy);

        Assert.Equal("D113", finding.Code);
        Assert.Equal(new object[] { "G5" }, finding.MessageArgs);
        var broken = Assert.Single(UnnamedTemplateCopies.Find(arrangement, _beats));
        Assert.Same(level.Chords[1], broken.Chord);
        Assert.Equal(1, broken.Named.Id);
    }

    [Fact]
    public void TheFix_MendsTheRepeats_LeavesTheIntendedCopies_AndUndoRestores()
    {
        var (arrangement, level) = Chart();
        var notesBefore = level.Chords.Select(Frets).ToList();
        Assert.Equal(RepeatChordReason.SameGripOtherName, Verdict(arrangement, level, level.Chords[1]));
        var finding = Findings(arrangement).Single(i => i.Type == ArrangementIssueType.UnnamedTemplateCopy);

        var fix = IssueFixPlanner.Default(FixedChordNamingPolicy.Default, finding, arrangement, level, _beats);
        Assert.NotNull(fix);
        fix.Execute();

        // Shape A: the broken chord and the two repeats after it follow G5. Shape E keeps its intended copies.
        Assert.Equal([1, 1, 1, 1, 3, 2, 4, 1, 2, 2], level.Chords.Select(c => c.TemplateId));
        Assert.Equal([0, 1, 2, 3, 4], arrangement.ChordTemplates.Select(t => t.Id));
        Assert.Equal([1, 3, 2, 4, 1], level.HandShapes.Select(h => h.TemplateId));
        Assert.Equal(notesBefore, level.Chords.Select(Frets).ToList());
        Assert.All(level.Chords.Skip(1).Take(3), c => Assert.Equal(RepeatChordReason.Repeat, Verdict(arrangement, level, c)));
        Assert.Equal(RepeatChordReason.Repeat, Verdict(arrangement, level, level.Chords[9]));
        Assert.Empty(UnnamedTemplateCopies.Find(arrangement, _beats));

        fix.Undo();
        Assert.Equal([1, 2, 2, 2, 3, 2, 4, 1, 2, 2], level.Chords.Select(c => c.TemplateId));
    }

    // 0 D5, 1 G5, 2 unnamed G5 copy, 3 C5. The copy carries only the chords after the first on G5.
    private static (Arrangement Arrangement, ChartLevel Level) EmptyingChart(bool keepIntendedCopy)
    {
        var arrangement = new Arrangement { ArrangementType = ArrangementType.Rhythm, StringCount = 6 };
        for (var s = 0; s < 6; s++) arrangement.TuningPitches.Add(new TuningOffset(0));
        arrangement.ChordTemplates.Add(Template(0, "D5", D5, [1, 3, 4]));
        arrangement.ChordTemplates.Add(Template(1, "G5", G5, [1, 3, 4]));
        arrangement.ChordTemplates.Add(Template(2, "", G5, [1, 3, 4]));
        arrangement.ChordTemplates.Add(Template(3, "C5", C5, [1, 3, 4]));
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        Shape(level, 1, 5, 1);
        Strum(level, 1, 1, G5);
        Strum(level, 2, 2, G5);
        Strum(level, 3, 2, G5);
        Shape(level, 5, 7, 3);
        Strum(level, 5, 3, C5);
        if (keepIntendedCopy)
        {
            Shape(level, 7, 9, 2);
            Strum(level, 7, 2, G5);
        }

        return (arrangement, level);
    }

    [Fact]
    public void TheFix_DropsTheCopyItEmptied_RemapsIds_AndUndoRestoresEverything()
    {
        var (arrangement, level) = EmptyingChart(keepIntendedCopy: false);
        var finding = Findings(arrangement).Single(i => i.Type == ArrangementIssueType.UnnamedTemplateCopy);
        var copy = arrangement.ChordTemplates[2];

        var fix = IssueFixPlanner.Default(FixedChordNamingPolicy.Default, finding, arrangement, level, _beats);
        Assert.NotNull(fix);
        fix.Execute();

        Assert.DoesNotContain(arrangement.ChordTemplates, t => ReferenceEquals(t, copy));
        Assert.Equal(["D5", "G5", "C5"], arrangement.ChordTemplates.Select(t => t.Name));
        Assert.Equal([0, 1, 2], arrangement.ChordTemplates.Select(t => t.Id));
        Assert.Equal([1, 1, 1, 2], level.Chords.Select(c => c.TemplateId));
        Assert.Equal([1, 2], level.HandShapes.Select(h => h.TemplateId));

        fix.Undo();
        Assert.Equal([0, 1, 2, 3], arrangement.ChordTemplates.Select(t => t.Id));
        Assert.Same(copy, arrangement.ChordTemplates[2]);
        Assert.Equal([1, 2, 2, 3], level.Chords.Select(c => c.TemplateId));
        Assert.Equal([1, 3], level.HandShapes.Select(h => h.TemplateId));
    }

    [Fact]
    public void TheFix_KeepsACopyAnIntendedChordStillUses()
    {
        var (arrangement, level) = EmptyingChart(keepIntendedCopy: true);
        var finding = Findings(arrangement).Single(i => i.Type == ArrangementIssueType.UnnamedTemplateCopy);

        var fix = IssueFixPlanner.Default(FixedChordNamingPolicy.Default, finding, arrangement, level, _beats);
        Assert.NotNull(fix);
        fix.Execute();

        Assert.Equal([0, 1, 2, 3], arrangement.ChordTemplates.Select(t => t.Id));
        Assert.Equal([1, 1, 1, 3, 2], level.Chords.Select(c => c.TemplateId));
        Assert.Equal([1, 3, 2], level.HandShapes.Select(h => h.TemplateId));
        fix.Undo();
        Assert.Equal([1, 2, 2, 3, 2], level.Chords.Select(c => c.TemplateId));
    }

    [Fact]
    public void ACopyThatDiffersOnlyInFingers_IsNeverACopy()
    {
        var named = Template(0, "D5", D5, [1, 3, 4]);
        var otherFingers = Template(1, "", D5, [1, 3, 3]);
        var exact = Template(2, "", D5, [1, 3, 4]);
        var arpeggio = Template(3, "", D5, [1, 3, 4]);
        arpeggio.Arpeggio = true;

        Assert.False(UnnamedTemplateCopies.IsExactCopy(otherFingers, named));
        Assert.False(UnnamedTemplateCopies.IsExactCopy(arpeggio, named));
        Assert.True(UnnamedTemplateCopies.IsExactCopy(exact, named));

        var arrangement = new Arrangement { ArrangementType = ArrangementType.Rhythm, StringCount = 6 };
        arrangement.ChordTemplates.Add(named);
        arrangement.ChordTemplates.Add(otherFingers);
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        Shape(level, 1, 3, 0);
        Strum(level, 1, 0, D5);
        Strum(level, 2, 1, D5);
        Assert.Empty(UnnamedTemplateCopies.Find(arrangement, _beats));
        Assert.Null(UnnamedTemplateCopies.Fix(arrangement, _beats));
    }

    private List<ArrangementIssue> Findings(Arrangement arrangement) =>
        [.. new ArrangementValidationService(new FakeAppLogger()).Validate(arrangement, _beats)];

    private RepeatChordReason Verdict(Arrangement arrangement, ChartLevel level, Chord chord) =>
        RepeatChords.Explain(arrangement.ChordTemplates, level.Notes, level.Chords, level.HandShapes, _beats)[chord].Reason;

    private static string Frets(Chord chord) => string.Join(",", chord.ChordNotes.Select(n => $"{n.StringIndex}:{n.Fret}"));

    private static ChordTemplate Template(int id, string name, (int String, int Fret)[] frets, int[] fingers)
    {
        var template = new ChordTemplate { Id = id, Name = name, Unnamed = name.Length == 0 };
        for (var i = 0; i < frets.Length; i++)
        {
            template.Frets[frets[i].String] = frets[i].Fret;
            template.Fingers[frets[i].String] = fingers[i];
        }

        return template;
    }

    private static void Shape(ChartLevel level, int from, int to, int templateId) => level.HandShapes.Add(new HandShape
    {
        Position = new FractionalPosition(from), EndPosition = new FractionalPosition(to), TemplateId = templateId
    });

    private static void Strum(ChartLevel level, int beat, int templateId, (int String, int Fret)[] frets, bool tremolo = false)
    {
        var chord = new Chord { Position = new FractionalPosition(beat), TemplateId = templateId };
        foreach (var (s, f) in frets) chord.ChordNotes.Add(new ChordNote { StringIndex = s, Fret = f, Tremolo = tremolo });
        level.Chords.Add(chord);
    }
}
