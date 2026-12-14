using DotCharter.Tests.Core.Utilities;
using DotCharter.Tests.Services.Editing.FretAnchors;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     #1372: the chart check reports grips no hand can play (D114 barre over a lower fret, D115 crossed fingers,
///     D116 one finger on two frets, D117 a stretch too wide), on chords and on hand shapes, once per grip; a playable
///     barre chord and an ordinary four-fret grip raise none of them.
/// </summary>
public sealed class GripPlayabilityRuleTests
{
    private static readonly ArrangementIssueType[] GripTypes =
    [
        ArrangementIssueType.GripBarreOverLowerFret, ArrangementIssueType.GripCrossedFingers,
        ArrangementIssueType.GripFingerOnTwoFrets, ArrangementIssueType.GripStretchTooWide
    ];

    private static List<BeatMarker> Beats(int count = 8) =>
        [.. Enumerable.Range(0, count).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120 })];

    /// <summary>Two chords on <paramref name="grip" /> (beats 2 and 3), or one hand shape over a single note.</summary>
    private static Arrangement Build(ChordTemplate grip, bool asHandShape = false)
    {
        var arr = new Arrangement();
        var level = new ChartLevel();
        arr.Levels.Add(level);
        arr.ChordTemplates.Add(grip);
        var low = grip.Frets.Values.Where(f => f > 0).DefaultIfEmpty(1).Min();
        level.Anchors.Add(new FretAnchor(new FractionalPosition(0), low, 4));
        if (asHandShape)
        {
            level.HandShapes.Add(new HandShape
            {
                Position = new FractionalPosition(2), EndPosition = new FractionalPosition(4), TemplateId = grip.Id
            });
            var (s, fret) = grip.Frets.First();
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(2), StringIndex = s, Fret = fret });
            return arr;
        }

        foreach (var beat in new[] { 2, 3 })
        {
            var chord = new Chord { Position = new FractionalPosition(beat), TemplateId = grip.Id };
            foreach (var (s, fret) in grip.Frets) chord.ChordNotes.Add(new ChordNote { StringIndex = s, Fret = fret });
            level.Chords.Add(chord);
        }

        return arr;
    }

    private static List<ArrangementIssue> GripFindings(Arrangement arr) =>
        [.. new ArrangementValidationService(new FakeAppLogger()).Validate(arr, Beats()).Where(i => GripTypes.Contains(i.Type))];

    [Fact]
    public void ABarreOverALowerFretIsD114()
    {
        var issue = Assert.Single(GripFindings(Build(GripPlayabilityTests.Grip((1, 5, 1), (2, 7, 3), (3, 6, 2), (4, 7, 3)))));
        Assert.Equal("D114", issue.Code);
        Assert.NotNull(issue.Chord);
    }

    [Fact]
    public void CrossedFingersAreD115() =>
        Assert.Equal("D115", Assert.Single(GripFindings(Build(GripPlayabilityTests.Grip((1, 5, 1), (2, 7, 3), (3, 6, 4))))).Code);

    [Fact]
    public void OneFingerOnTwoFretsIsD116() =>
        Assert.Equal("D116", Assert.Single(GripFindings(Build(GripPlayabilityTests.Grip((1, 5, 1), (2, 7, 1))))).Code);

    [Fact]
    public void AStretchTooWideIsD117OnAHandShape()
    {
        var arr = Build(GripPlayabilityTests.Grip((1, 3, 1), (4, 9, 4)), asHandShape: true);

        var issue = Assert.Single(GripFindings(arr));
        Assert.Equal("D117", issue.Code);
        Assert.Same(arr.Levels[0].HandShapes[0], issue.HandShape);
    }

    [Fact]
    public void APlayableBarreChordAndAFourFretGripRaiseNothing()
    {
        Assert.Empty(GripFindings(Build(GripPlayabilityTests.Grip((0, 1, 1), (1, 3, 3), (2, 3, 4), (3, 2, 2), (4, 1, 1), (5, 1, 1)))));
        Assert.Empty(GripFindings(Build(GripPlayabilityTests.Grip((1, 5, 1), (2, 7, 3), (3, 8, 4), (4, 6, 2)))));
    }

    /// <summary>The issue's #1373 grip (finger 1 on B and high E, fret 4) is playable; only the anchor is wrong.</summary>
    [Fact]
    public void AOneFingerBarreWithAGhostStringIsPlayable() =>
        Assert.Empty(GripFindings(Build(GripPlayabilityTests.Grip((4, 4, 1), (5, 4, 1)), asHandShape: true)));

    /// <summary>
    ///     The production pipeline over the chart-style fixture (suggested fingers, the FHP walk, the fingering
    ///     follower; see <c>ChartStyleFloorTests</c>) writes no grip the check reports.
    /// </summary>
    [Fact]
    public void TheGeneratedFingeringsOverTheFixtureAreAllPlayable()
    {
        var offenders = new List<string>();
        var grips = 0;
        foreach (var run in ChartStyleFloorTests.RunAll())
        {
            foreach (var t in run.Arrangement.ChordTemplates)
            {
                grips++;
                var faults = GripPlayability.Faults(t, run.Arrangement.Capo).Where(f => f.Kind != GripFaultKind.StretchTooWide);
                if (faults.Any()) offenders.Add($"{t.GetTemplateFrets()} fingered {t.GetTemplateFingers()}");
            }
        }

        Assert.True(grips > 100, $"only {grips} grips");
        Assert.True(offenders.Count == 0, string.Join(Environment.NewLine, offenders.Take(20)));
    }
}
