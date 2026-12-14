using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.HandShapes;
using DotCharter.Services.Export.Rocksmith;
using DotCharter.Services.Parsing.GuitarPro;

namespace DotCharter.Tests.Services.Editing.ChordShapes;

/// <summary>
///     #1282: with "Name only the first chord of a hand shape" on (the default), Guitar Pro import and Generate hand
///     shapes used to point every later chord of a hand shape that played the same named grip at an unnamed copy
///     of it. The export writes the copy under its own chord id, so the game never drew those chords as repeats.
///     Now a chord that would ship as a repeat keeps the named template, and the export's own repeat rule turns it
///     into the game's repeat box (which shows no name).
/// </summary>
public sealed class HandShapeRepeatGripTests
{
    private static readonly (int String, int Fret)[] AMinor = [(1, 0), (2, 2), (3, 2), (4, 1), (5, 0)];

    [Fact]
    public void GuitarProImport_KeepsTheNamedTemplateOnEveryChordOfAHandShape()
    {
        var arrangement = Standard();
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        for (var beat = 0; beat < 4; beat++) level.Chords.Add(Strum(beat, -1));

        GpPostProcessor.Run(FixedChordNamingPolicy.Default, level, arrangement);

        var template = Assert.Single(arrangement.ChordTemplates);
        Assert.False(template.Unnamed);
        Assert.All(level.Chords, c => Assert.Equal(template.Id, c.TemplateId));
        Assert.Equal(template.Id, Assert.Single(level.HandShapes).TemplateId);
    }

    [Fact]
    public void GenerateHandShapes_KeepsTheNamedTemplate_SoTheLaterChordsShipAsRepeats()
    {
        var arrangement = Standard();
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        arrangement.ChordTemplates.Add(Grip(0, "Am"));
        for (var beat = 0; beat < 3; beat++) level.Chords.Add(Strum(beat, -1));

        var actions = ArrangementHandShapeGenerator.BuildActions(FixedChordNamingPolicy.Default, arrangement, ArrangementHandShapeGenerator.Plan(FixedChordNamingPolicy.Default, arrangement));
        foreach (var action in actions) action.Execute();

        Assert.Single(arrangement.ChordTemplates);
        Assert.All(level.Chords, c => Assert.Equal(0, c.TemplateId));
        var beats = Enumerable.Range(0, 16).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120 }).ToList();
        var verdicts = RepeatChords.Explain(arrangement.ChordTemplates, level.Notes, level.Chords, level.HandShapes, beats);
        Assert.NotEqual(RepeatChordReason.DifferentTemplate, verdicts[level.Chords[1]].Reason);
        Assert.NotEqual(RepeatChordReason.DifferentTemplate, verdicts[level.Chords[2]].Reason);

        foreach (var action in Enumerable.Reverse(actions)) action.Undo();
        Assert.Single(arrangement.ChordTemplates);
        Assert.All(level.Chords, c => Assert.Equal(-1, c.TemplateId));
    }

    private static Arrangement Standard()
    {
        var arrangement = new Arrangement { ArrangementType = ArrangementType.Lead, StringCount = 6 };
        for (var s = 0; s < 6; s++) arrangement.TuningPitches.Add(new TuningOffset(0));
        return arrangement;
    }

    private static ChordTemplate Grip(int id, string name)
    {
        var template = new ChordTemplate { Id = id, Name = name };
        foreach (var (stringIndex, fret) in AMinor) template.Frets[stringIndex] = fret;
        template.Fingers[2] = 2;
        template.Fingers[3] = 3;
        template.Fingers[4] = 1;
        return template;
    }

    private static Chord Strum(int beat, int templateId)
    {
        var chord = new Chord
        {
            Position = new FractionalPosition(beat), NotationDuration = new Fraction(1, 1), TemplateId = templateId
        };
        foreach (var (stringIndex, fret) in AMinor)
            chord.ChordNotes.Add(new ChordNote { StringIndex = stringIndex, Fret = fret, Sustain = new FractionalPosition(1) });
        return chord;
    }
}
