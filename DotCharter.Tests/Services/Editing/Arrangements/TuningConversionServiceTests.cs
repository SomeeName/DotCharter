using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Arrangements;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.FretAnchors;
using DotCharter.Services.Editing.Refret;
using DotCharter.Tests.Presentation.Dialogs;

namespace DotCharter.Tests.Services.Editing.Arrangements;

/// <summary>
///     Arrangements ▸ Convert tuning: a copy in another tuning or string count, every note at its pitch or that
///     pitch moved with its measure by an octave, and a report of every octave move and every slide or hammer-on that
///     now crosses strings.
/// </summary>
public sealed class TuningConversionServiceTests
{
    private static readonly TuningConversionTarget BassEadg = new(4, [0, 0, 0, 0]);

    [Fact]
    public void Five_string_low_b_riff_and_octave_figure_convert_to_eadg_an_octave_up_and_are_reported()
    {
        var project = Project(FiveStringBass());
        var bass = project.Arrangements[0];
        var level = bass.Levels[0];
        // Measure 1: a low-B riff. Measure 2: an octave pop B0-B1. Measure 3: notes the four-string plays as they are.
        AddNotes(level, 0, (0, 0), (0, 0), (0, 3), (1, 0));
        AddNotes(level, 4, (0, 0), (2, 2), (0, 0), (2, 2));
        AddNotes(level, 8, (1, 0), (1, 3), (2, 2), (3, 0));
        var before = Sounding(bass, level);

        var result = Converter().Convert(project, bass, BassEadg);

        var copy = result.Arrangement;
        Assert.Equal(4, copy.StringCount);
        Assert.Equal(["E", "A", "D", "G"], copy.Tuning);
        var after = Sounding(copy, copy.Levels[0]);
        Assert.Equal(before.Count, after.Count);
        for (var i = 0; i < before.Count; i++)
        {
            var expected = before[i].Position.BeatId < 8 ? before[i].Pitch + 12 : before[i].Pitch;
            Assert.Equal((before[i].Position, expected), (after[i].Position, after[i].Pitch));
        }

        // The octave pop keeps its octave.
        Assert.Equal(12, after[5].Pitch - after[4].Pitch);
        // Measure 3's notes keep their strings (E is string 0 now) and frets.
        Assert.Equal([(0, 0), (0, 3), (1, 2), (2, 0)], copy.Levels[0].Notes.Where(n => n.Position.BeatId >= 8).Select(n => (n.StringIndex, n.Fret)));

        var octaves = result.Report.Where(n => n.Kind == TuningConversionNoteKind.OctaveUp).ToList();
        Assert.Equal([1, 2], octaves.Select(n => n.Measure));
        Assert.All(octaves, n => Assert.Equal((4, 12), (n.Count, n.Semitones)));
        Assert.Equal(2, result.OctaveMoves);
        Assert.Contains("measure 2: 4 notes moved up an octave", result.Report.Select(n => n.Describe()));

        // The source is untouched and the copy is not in the project.
        Assert.Equal(5, bass.StringCount);
        Assert.Equal((0, 0), (level.Notes[0].StringIndex, level.Notes[0].Fret));
        Assert.Single(project.Arrangements);
    }

    [Fact]
    public void Same_tuning_gives_an_identical_copy_with_no_report()
    {
        var project = Project(Guitar());
        var guitar = project.Arrangements[0];
        var level = guitar.Levels[0];
        AddNotes(level, 0, (0, 3), (1, 5), (2, 7), (5, 12));
        var chord = new Chord { Position = new FractionalPosition(4), TemplateId = 0 };
        chord.ChordNotes.Add(new ChordNote { StringIndex = 0, Fret = 3 });
        chord.ChordNotes.Add(new ChordNote { StringIndex = 1, Fret = 5 });
        guitar.ChordTemplates.Add(new ChordTemplate { Id = 0, Name = "G5", Frets = new() { [0] = 3, [1] = 5 }, Fingers = new() { [0] = 1, [1] = 3 } });
        level.Chords.Add(chord);
        level.HandShapes.Add(new HandShape { Position = new FractionalPosition(4), EndPosition = new FractionalPosition(5), TemplateId = 0 });

        var result = Converter().Convert(project, guitar, new TuningConversionTarget(6, [0, 0, 0, 0, 0, 0], "Copy"));

        var copy = result.Arrangement;
        Assert.Empty(result.Report);
        Assert.Equal("Copy", copy.Name);
        Assert.Equal(level.Notes.Select(n => (n.Position, n.StringIndex, n.Fret)), copy.Levels[0].Notes.Select(n => (n.Position, n.StringIndex, n.Fret)));
        Assert.Equal(chord.ChordNotes.Select(n => (n.StringIndex, n.Fret)), copy.Levels[0].Chords[0].ChordNotes.Select(n => (n.StringIndex, n.Fret)));
        var template = Assert.Single(copy.ChordTemplates);
        Assert.Equal((0, "G5", 3, 5, 3), (template.Id, template.Name, template.Frets[0], template.Frets[1], template.Fingers[1]));
        Assert.Equal(0, copy.Levels[0].HandShapes[0].TemplateId);
    }

    [Fact]
    public void Drop_d_keeps_the_strings_that_sound_the_same_and_moves_the_low_string_up_two_frets()
    {
        var project = Project(Guitar());
        var guitar = project.Arrangements[0];
        var level = guitar.Levels[0];
        AddNotes(level, 0, (0, 0), (0, 3), (1, 2), (2, 2));
        AddNotes(level, 4, (3, 4), (4, 5), (5, 3), (1, 7));

        var result = Converter().Convert(project, guitar, new TuningConversionTarget(6, [-2, 0, 0, 0, 0, 0]));

        var notes = result.Arrangement.Levels[0].Notes;
        Assert.Equal("E_DROP_D", result.Arrangement.TuningType);
        Assert.Equal([(0, 2), (0, 5), (1, 2), (2, 2), (3, 4), (4, 5), (5, 3), (1, 7)], notes.Select(n => (n.StringIndex, n.Fret)));
        Assert.Empty(result.Report);
    }

    [Fact]
    public void A_slide_and_a_hammer_on_that_must_cross_strings_are_reported()
    {
        var project = Project(Guitar());
        var guitar = project.Arrangements[0];
        var level = guitar.Levels[0];
        // F2 slides up to E4 on the low string, then F2 hammers on to E4. With the low string up to F#2 neither F2 plays,
        // so both measures move up an octave, and F3 and E5 share no string.
        AddNotes(level, 0, (0, 1), (0, 24));
        level.Notes[0].SlideTo = 24;
        AddNotes(level, 4, (0, 1), (0, 24));
        level.Notes[3].Hopo = HopoType.HammerOn;

        var result = Converter().Convert(project, guitar, new TuningConversionTarget(6, [2, 0, 0, 0, 0, 0]));

        Assert.Contains(result.Report, n => n is { Kind: TuningConversionNoteKind.SlideCrossesStrings, Measure: 1 });
        Assert.Contains(result.Report, n => n is { Kind: TuningConversionNoteKind.LegatoCrossesStrings, Measure: 2 });
        Assert.Equal(2, result.Crossings);
        Assert.Equal(2, result.OctaveMoves);
        var notes = result.Arrangement.Levels[0].Notes;
        Assert.NotEqual(notes[0].StringIndex, notes[1].StringIndex);
    }

    [Fact]
    public void The_command_adds_the_copy_as_one_undo_step()
    {
        var project = Project(FiveStringBass());
        AddNotes(project.Arrangements[0].Levels[0], 0, (0, 0), (1, 0));
        var state = new ProjectState { ActiveProject = project, ActiveArrangement = project.Arrangements[0] };
        var history = new HistoryService(new FakeAppLogger());
        var command = new ArrangementTuningConversionCommand(Converter(), state, history,
            RecordingProxy.Create<IChartEditorSurface>().Proxy, new FakeAppLogger());

        var outcome = command.ConvertActive(BassEadg);

        Assert.True(outcome.Result.Succeeded);
        Assert.Equal(new object[] { "Bass (E A D G)", 1, 0 }, outcome.Result.Args);
        Assert.Equal(2, project.Arrangements.Count);
        history.Undo();
        Assert.Single(project.Arrangements);
        history.Redo();
        Assert.Same(outcome.Conversion!.Arrangement, project.Arrangements[1]);
    }

    [Fact]
    public void The_proposal_step_adds_the_copy_and_carries_the_report_as_notes()
    {
        var project = Project(FiveStringBass());
        AddNotes(project.Arrangements[0].Levels[0], 0, (0, 0), (1, 0));
        var planner = new ConvertArrangementTuningStepPlanner();

        var plan = planner.Plan(project, new ConvertArrangementTuningStep(new ChartArrangementTarget(0, "Bass"), [0, 0, 0, 0], "Bass EADG"));
        var refused = planner.Plan(project, new ConvertArrangementTuningStep(new ChartArrangementTarget(0, "Bass"), [], null));

        Assert.Null(plan.Rejection);
        Assert.Equal(["measure 1: 2 notes moved up an octave"], plan.Notes);
        plan.Action!.Execute();
        Assert.Equal("Bass EADG", project.Arrangements[1].Name);
        Assert.Equal(ChartProposalRejectionCodes.SettingRange, refused.Rejection!.Code);
    }

    internal static TuningConversionService Converter()
    {
        var anchors = new FretAnchorGenerationService();
        var fingering = new FingeringGenerationService();
        return new TuningConversionService(new RefretService(anchors, fingering), anchors, fingering);
    }

    private static ChartProject Project(Arrangement arrangement)
    {
        var project = new ChartProject();
        for (var i = 0; i < 16; i++)
            project.Beats.Add(new BeatMarker { Time = i * 500, Bpm = 120, IsMeasure = i % 4 == 0 });
        project.Arrangements.Add(arrangement);
        return project;
    }

    private static Arrangement FiveStringBass()
    {
        var bass = new Arrangement { Name = "Bass", ArrangementType = ArrangementType.Bass, StringCount = 5, Tuning = ["B", "E", "A", "D", "G"] };
        foreach (var step in new[] { -5, -5, -5, -5, -4 }) bass.TuningPitches.Add(new TuningOffset(step));
        bass.Levels.Add(new ChartLevel());
        return bass;
    }

    private static Arrangement Guitar()
    {
        var guitar = new Arrangement { Name = "Lead" };
        for (var i = 0; i < 6; i++) guitar.TuningPitches.Add(new TuningOffset(0));
        guitar.Levels.Add(new ChartLevel());
        return guitar;
    }

    /// <summary>One note per beat from <paramref name="firstBeat" />, each (string, fret).</summary>
    private static void AddNotes(ChartLevel level, int firstBeat, params (int String, int Fret)[] notes)
    {
        for (var i = 0; i < notes.Length; i++)
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(firstBeat + i), StringIndex = notes[i].String, Fret = notes[i].Fret });
    }

    private static List<(FractionalPosition Position, int Pitch)> Sounding(Arrangement arrangement, ChartLevel level) =>
        [.. level.Notes.OrderBy(n => n.Position).Select(n => (n.Position, SoundingPitch.MidiFor(arrangement, n.StringIndex, n.Fret) ?? -1))];
}
