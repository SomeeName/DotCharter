namespace DotCharter.Services.Editing.Proposals;

/// <summary>How a place a step names reads in its one-line description.</summary>
public enum ChartStepPlaceRole
{
    /// <summary>Where the step works ("34.1").</summary>
    At = 0,

    /// <summary>A second place inside the first, where it splits or cuts ("at 34.2+1/2").</summary>
    Inside = 1,

    /// <summary>Where it moves something to ("→ 35.1").</summary>
    To = 2,

    /// <summary>The end of a range that starts at the place before it ("34.1–36.4").</summary>
    Through = 3
}

/// <summary>One place a step names, with how it reads.</summary>
public sealed record ChartStepPlace(FractionalPosition Position, ChartStepPlaceRole Role);

/// <summary>
///     The places a chart step names, read off its contract, so the review block can say in one short line what
///     each step does ("split hand shape 34.1 at 34.2+1/2") for any step, including steps added later: every position
///     property in declaration order, and a range's start and end. A property named for a destination (To, MoveTo, NewAt,
///     PasteAt) reads as a move, any other second position as a place inside the first.
/// </summary>
public static class ChartStepPlaces
{
    /// <summary>The places <paramref name="step" /> names, at most two; empty for a step over a whole arrangement or project.</summary>
    public static IReadOnlyList<ChartStepPlace> Of(ChartOperationStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var places = new List<ChartStepPlace>();
        foreach (var property in step.GetType().GetProperties())
        {
            var value = property.GetValue(step);
            if (value is ChordStepSpan span)
            {
                places.Add(new ChartStepPlace(span.Start, ChartStepPlaceRole.At));
                if (span.End != span.Start) places.Add(new ChartStepPlace(span.End, ChartStepPlaceRole.Through));
            }
            else if (value is FractionalPosition at)
            {
                places.Add(new ChartStepPlace(at, places.Count == 0 ? ChartStepPlaceRole.At : RoleOf(property.Name)));
            }
        }

        return places.Take(2).ToList();
    }

    /// <summary>A position in the grid spelling the tools use: "measure.beat", plus "+n/d" of a beat between beats (1-based).</summary>
    public static string Spell(IList<BeatMarker> beats, FractionalPosition position)
    {
        ArgumentNullException.ThrowIfNull(beats);
        var measure = 1;
        var start = 0;
        var last = Math.Min(position.BeatId, beats.Count - 1);
        for (var i = 1; i <= last; i++)
        {
            if (!beats[i].IsMeasure) continue;
            measure++;
            start = i;
        }

        var text = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{measure}.{position.BeatId - start + 1}");
        return position.Fraction.Numerator == 0 ? text : $"{text}+{position.Fraction}";
    }

    private static ChartStepPlaceRole RoleOf(string name) =>
        name is "To" or "MoveTo" or "NewAt" or "PasteAt" ? ChartStepPlaceRole.To
        : name is "End" or "Through" or "EndAt" ? ChartStepPlaceRole.Through
        : ChartStepPlaceRole.Inside;
}
