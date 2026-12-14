using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Validation;

/// <summary>
///     Turns a slide-in mark (<see cref="IGuitarSound.SlideIn" />) into a real slide, for the I49 fix and the
///     <c>slideInToSlide</c> step. The target gets a short start note a 16th note earlier on its string, linked into it
///     and sliding to its fret, played with the target's finger; the mark on the target is cleared. The start fret is
///     <see cref="RocksmithSlideIns.StartFret(IGuitarSound, FractionalPosition, FractionalPosition, IList{FretAnchor}, int, int)" />:
///     the charter's own start fret, else the previous hand position's finger, else two frets away (one fret when two
///     would leave the neck). Nothing is planned for a note with no room a 16th earlier (a sound on the same string
///     there, or the start of the song), an open string, or a mark with no fret to start from.
/// </summary>
public static class SlideInConversion
{
    private static readonly FractionalPosition Lead = new(0, RocksmithSlideIns.LeadIn);

    /// <summary>One undo step that converts the marked note of an I49 finding, or null.</summary>
    public static IChartAction? For(Arrangement arrangement, ChartLevel level, ArrangementIssue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        return issue is { Type: ArrangementIssueType.LeftoverSlideIn, Note: { } note } ? Plan(arrangement, level, [note]).Action : null;
    }

    /// <summary>The conversion of each of <paramref name="targets" /> that can be done, as one undo step, and how many were left.</summary>
    public static (IChartAction? Action, int Converted, int Skipped) Plan(Arrangement arrangement, ChartLevel level,
        IEnumerable<GuitarNote> targets)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(level);
        var anchors = level.Anchors.ToList();
        var starts = new List<GuitarNote>();
        var cleared = new List<(GuitarNote Target, GuitarNote After)>();
        var skipped = 0;
        foreach (var target in targets.OrderBy(t => t.Position).ToList())
        {
            if (target.SlideIn == SlideInDirection.None) continue;
            var start = StartFor(arrangement, level, anchors, starts, target);
            if (start == null)
            {
                skipped++;
                continue;
            }

            var after = target.Clone();
            after.SlideIn = SlideInDirection.None;
            after.SlideInFret = null;
            starts.Add(start);
            cleared.Add((target, after));
        }

        if (starts.Count == 0) return (null, 0, skipped);
        var action = new CompositeAction(
        [
            new AddNotesAction(level.Notes, starts),
            new MutateNotesAction(level.Notes, cleared.Select(c => c.Target).ToList(), cleared.Select(c => c.Target.Clone()).ToList(),
                cleared.Select(c => c.After).ToList())
        ]);
        return (action, starts.Count, skipped);
    }

    private static GuitarNote? StartFor(Arrangement arrangement, ChartLevel level, List<FretAnchor> anchors, List<GuitarNote> planned,
        GuitarNote target)
    {
        if (!level.Notes.Contains(target) || target.Fret <= 0) return null;
        var at = target.Position - Lead;
        if (at < FractionalPosition.Zero || Occupied(level, planned, target, at)) return null;
        var fret = RocksmithSlideIns.StartFret(target, at, target.Position, anchors, RocksmithSlideIns.DefaultFretDistance, arrangement.Capo)
                   ?? RocksmithSlideIns.StartFret(target, at, target.Position, anchors, RocksmithSlideIns.MinFretDistance, arrangement.Capo);
        if (fret is not { } startFret) return null;
        return new GuitarNote
        {
            Position = at,
            Sustain = Lead,
            StringIndex = target.StringIndex,
            Fret = startFret,
            SlideTo = target.Fret,
            LinkNext = true,
            NotationDuration = RocksmithSlideIns.LeadIn,
            LeftHandFinger = target.LeftHandFinger
        };
    }

    // A sound on the target's string that plays anywhere in [at, target) leaves no room for the start note.
    private static bool Occupied(ChartLevel level, List<GuitarNote> planned, GuitarNote target, FractionalPosition at)
    {
        bool Hits(FractionalPosition from, FractionalPosition to) => from < target.Position && (from >= at || to > at);
        return level.Notes.Concat(planned).Any(n => !ReferenceEquals(n, target) && n.StringIndex == target.StringIndex
                                                    && Hits(n.Position, n.EndPosition))
               || level.Chords.Any(c => c.ChordNotes.Any(cn => cn.StringIndex == target.StringIndex && Hits(c.Position, c.Position + cn.Sustain)));
    }
}
