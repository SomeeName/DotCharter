using DotCharter.Services.Editing.Collisions;
using DotCharter.Services.Editing.HandShapes;

namespace DotCharter.Tests.Services.Editing.HandShapes;

/// <summary>
///     Lengthening a hand shape with the wheel must be able to carry it over the next
///     note. Each test steps the end with <see cref="HandShapeLengthStep.NextEnd" /> and then runs the
///     real spacing pass, the way a committed wheel tick does.
/// </summary>
public sealed class HandShapeLengthStepTests
{
    // One wheel step is 1/32 beat; the min note distance is 1/16 beat, so a single step can
    // never jump over the gap before a note (the stuck case from the issue log).
    private static readonly FractionalPosition Step = new(new Fraction(1, 32));
    private static readonly AppConfig Config = new()
    {
        MinNoteDistanceMode = MinNoteDistanceMode.BeatFraction,
        MinNoteDistanceDivisor = 16
    };

    private static FractionalPosition Beat(int whole, int num = 0, int den = 1) => new(whole, new Fraction(num, den));

    private static List<BeatMarker> Beats()
    {
        var beats = new List<BeatMarker>();
        for (var i = 0; i < 16; i++) beats.Add(new BeatMarker { Time = i * 500.0, Bpm = 120, IsMeasure = i % 4 == 0 });
        return beats;
    }

    /// <summary>A shape from beat 1 to 2 after the spacing pass: a gap before a note at beat 2, if there is one.</summary>
    private static (ChartLevel Level, HandShape Shape) ShapeBeforeNotes(params FractionalPosition[] notes)
    {
        var level = new ChartLevel();
        foreach (var at in notes) level.Notes.Add(new GuitarNote { Position = at, StringIndex = 0, Fret = 3 });
        var shape = new HandShape { Position = Beat(1), EndPosition = Beat(2), TemplateId = 0 };
        level.HandShapes.Add(shape);
        ChartSpacingEnforcer.EnforceLevel(level, Beats(), Config);
        return (level, shape);
    }

    private static void Wheel(ChartLevel level, HandShape shape, int sign)
    {
        var beats = Beats();
        var onsets = level.Notes.Select(n => n.Position).Concat(level.Chords.Select(c => c.Position)).Order().ToList();
        var minDistance = ChartSpacingEnforcer.GetMinDistance(shape.Position, beats, Config);
        var step = sign > 0 ? Step : FractionalPosition.Zero - Step;
        shape.EndPosition = HandShapeLengthStep.NextEnd(shape.Position, shape.EndPosition, step, onsets, minDistance);
        ChartSpacingEnforcer.EnforceLevel(level, beats, Config);
    }

    [Fact]
    public void Lengthening_FromAGapBeforeANote_CarriesTheShapeOverTheNote()
    {
        var (level, shape) = ShapeBeforeNotes(Beat(2), Beat(3));
        Assert.Equal(Beat(1, 15, 16), shape.EndPosition); // parked a gap before the note

        Wheel(level, shape, +1);
        Assert.Equal(Beat(2, 1, 32), shape.EndPosition); // the next grid step past the note
        Wheel(level, shape, +1);
        Wheel(level, shape, +1);
        Assert.Equal(Beat(2, 3, 32), shape.EndPosition);
    }

    [Fact]
    public void Lengthening_OverANoteRightBeforeTheNext_IsTrimmedAgainstTheNoteAfter()
    {
        // Notes at 2 and 2 1/32: a step past the first lands on the second, so it keeps going.
        var (level, shape) = ShapeBeforeNotes(Beat(2), Beat(2, 1, 32), Beat(3));

        Wheel(level, shape, +1);

        Assert.Equal(Beat(2, 2, 32), shape.EndPosition);
    }

    [Fact]
    public void Shortening_IsUnchanged()
    {
        var (level, shape) = ShapeBeforeNotes(Beat(2), Beat(3));

        Wheel(level, shape, -1);

        Assert.Equal(Beat(1, 29, 32), shape.EndPosition);
    }

    [Fact]
    public void LengtheningIntoTheGap_OfANoteItDoesNotCover_StillKeepsTheGap()
    {
        // The end at 1 59/64 steps to 1 61/64, inside the gap before the note at 2. The trim to
        // 1 60/64 still grows the shape, so the step stops there and the note keeps its gap.
        var level = new ChartLevel();
        level.Notes.Add(new GuitarNote { Position = Beat(2), StringIndex = 0, Fret = 3 });
        var shape = new HandShape { Position = Beat(1), EndPosition = Beat(1, 59, 64), TemplateId = 0 };
        level.HandShapes.Add(shape);

        Wheel(level, shape, +1);

        Assert.Equal(Beat(1, 15, 16), shape.EndPosition);
    }

    [Fact]
    public void Lengthening_WithNoNoteAhead_IsOneStep()
    {
        var (level, shape) = ShapeBeforeNotes();

        Wheel(level, shape, +1);

        Assert.Equal(Beat(2, 1, 32), shape.EndPosition);
    }
}
