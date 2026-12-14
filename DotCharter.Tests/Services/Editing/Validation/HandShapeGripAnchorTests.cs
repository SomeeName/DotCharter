using DotCharter.Services.Editing.FretAnchors;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     #1373: E04 checks the hand shape's own grip, not only chords. A single note under a hand shape whose
///     grip puts finger 1 on fret 4 (the played B string and a ghost gem on the high E, both finger 1) cannot
///     sit under an FHP on fret 2, because the FHP fret is where the index finger is. E04 only walked the
///     level's chords, so a grip played as single notes was never checked at all.
/// </summary>
public sealed class HandShapeGripAnchorTests
{
    private static List<BeatMarker> Beats(int count = 8) =>
        [.. Enumerable.Range(0, count).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120 })];

    /// <summary>FHP on <paramref name="anchorFret" />; a hand shape B4 + ghost high E4, both finger 1, over one B4 note.</summary>
    private static Arrangement Build(int anchorFret, bool withChord = false)
    {
        var arr = new Arrangement();
        var level = new ChartLevel();
        arr.Levels.Add(level);
        arr.ChordTemplates.Add(new ChordTemplate
        {
            Id = 0,
            Frets = new Dictionary<int, int> { [4] = 4, [5] = 4 },
            Fingers = new Dictionary<int, int> { [4] = 1, [5] = 1 }
        });
        level.Anchors.Add(new FretAnchor(new FractionalPosition(0), anchorFret, 4));
        level.HandShapes.Add(new HandShape
        {
            Position = new FractionalPosition(2), EndPosition = new FractionalPosition(4), TemplateId = 0, GhostMask = 1 << 5
        });
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(2), StringIndex = 4, Fret = 4 });
        if (withChord)
        {
            var chord = new Chord { Position = new FractionalPosition(3), TemplateId = 0 };
            chord.ChordNotes.Add(new ChordNote { StringIndex = 4, Fret = 4 });
            chord.ChordNotes.Add(new ChordNote { StringIndex = 5, Fret = 4 });
            level.Chords.Add(chord);
        }

        return arr;
    }

    private static IReadOnlyList<ArrangementIssue> Validate(Arrangement arr) =>
        new ArrangementValidationService(new FakeAppLogger()).Validate(arr, Beats());

    [Fact]
    public void AGripWithTheIndexOffTheFhpFretIsReportedOnTheHandShape()
    {
        var arr = Build(2);

        var issue = Assert.Single(Validate(arr), i => i.Type == ArrangementIssueType.IndexFingerNotOnAnchorFret);
        Assert.Equal("E04", issue.Code);
        Assert.Same(arr.Levels[0].HandShapes[0], issue.HandShape);
        Assert.Equal(2, issue.Anchor!.Fret);
    }

    [Fact]
    public void TheSameGripUnderAnFhpOnItsIndexFretIsFine() =>
        Assert.DoesNotContain(Validate(Build(4)), i => i.Type == ArrangementIssueType.IndexFingerNotOnAnchorFret);

    /// <summary>A chord on the shape's grip already gets E04; the shape does not repeat it.</summary>
    [Fact]
    public void AChordOnTheSameGripUnderTheShapeOwnsTheFinding()
    {
        var arr = Build(2, withChord: true);

        var issue = Assert.Single(Validate(arr), i => i.Type == ArrangementIssueType.IndexFingerNotOnAnchorFret);
        Assert.NotNull(issue.Chord);
    }

    /// <summary>The finding's fix works from the hand shape alone: it offers to move the FHP to fret 4.</summary>
    [Fact]
    public void TheHandShapeFindingOffersTheAnchorMove()
    {
        var arr = Build(2);
        var issue = Assert.Single(Validate(arr), i => i.Type == ArrangementIssueType.IndexFingerNotOnAnchorFret);

        var (repair, _) = IssueFixPlanner.Find(issue, arr, arr.Levels[0], Beats());

        Assert.NotNull(repair);
        Assert.Equal(4, repair!.MoveAnchorTo);
    }

    /// <summary>
    ///     The FHP generator never writes this case: over the issue's chart (the note and the shape, its anchors
    ///     cleared) the anchors it generates raise no E04.
    /// </summary>
    [Fact]
    public void TheFhpGeneratorPutsTheHandWhereTheGripsIndexIs()
    {
        var arr = Build(2);
        var level = arr.Levels[0];
        level.Anchors.Clear();
        var generated = new FretAnchorGenerationService().GenerateAnchors(level, chordTemplates: [.. arr.ChordTemplates],
            capo: arr.Capo, tuning: arr);
        foreach (var anchor in generated) level.Anchors.Add(anchor);

        Assert.NotEmpty(level.Anchors);
        Assert.DoesNotContain(Validate(arr), i => i.Type == ArrangementIssueType.IndexFingerNotOnAnchorFret);
    }

    /// <summary>
    ///     A shape grip with no finger 1 (2-3 on fret 9 under an FHP on fret 7) is left to I46: the hand-shape check
    ///     reads only an index the grip states.
    /// </summary>
    [Fact]
    public void AShapeGripWithNoFingerOneIsNotCheckedHere()
    {
        var arr = Build(7);
        var grip = arr.ChordTemplates[0];
        grip.Frets = new Dictionary<int, int> { [3] = 9, [4] = 9 };
        grip.Fingers = new Dictionary<int, int> { [3] = 2, [4] = 3 };
        arr.Levels[0].HandShapes[0].GhostMask = null;
        arr.Levels[0].Notes[0].Fret = 9;

        Assert.DoesNotContain(Validate(arr), i => i.Type == ArrangementIssueType.IndexFingerNotOnAnchorFret);
    }
}
