using DotCharter.Services.Editing.Lyrics;

namespace DotCharter.UI.Input.Tools.EventInteractionGestures;

/// <summary>
///     Moves several selected syllables by the same amount, so the gaps between them stay as they were.
///     The group stops at the nearest syllable OUTSIDE the selection, with the same minimum gap a single
///     drag keeps (<see cref="LyricDragGesture" />); the selected syllables never block each other.
///     A run of selected syllables that sits right after an unselected one in the same line pulls that
///     syllable's end along, and the last syllable of a run fills up to the next one in its line, as a
///     single drag does.
/// </summary>
public static class LyricGroupDrag
{
    /// <summary>A syllable's new start and end.</summary>
    public readonly record struct Move(LyricEvent Lyric, FractionalPosition Position, FractionalPosition End);

    /// <summary>An unselected syllable whose end follows the group (it sits before it in the same line).</summary>
    public readonly record struct NeighbourEnd(LyricEvent Lyric, FractionalPosition End);

    /// <summary>What a group move changes. Empty when the move does nothing.</summary>
    public sealed record Plan(IReadOnlyList<Move> Moves, IReadOnlyList<NeighbourEnd> NeighbourEnds)
    {
        public static readonly Plan Empty = new([], []);

        public bool IsEmpty => Moves.Count == 0;
    }

    private readonly record struct Slot(LyricEvent Lyric, LyricPhrase Phrase);

    /// <summary>A stretch of selected syllables with no unselected one between them, in track order.</summary>
    private readonly record struct Run(int First, int Last);

    /// <summary>
    ///     The shift closest to <paramref name="desired" /> that keeps every selected syllable clear of its
    ///     unselected neighbours, or null when there is no room to move at all.
    /// </summary>
    public static FractionalPosition? ClampShift(IList<LyricPhrase> phrases, IEnumerable<LyricEvent> members,
        FractionalPosition desired, IList<BeatMarker> beats, AppConfig config, FractionalPosition minimumLength)
    {
        var (slots, runs) = Layout(phrases, members);
        if (runs.Count == 0) return null;

        var shift = desired;
        foreach (var run in runs)
            shift = FractionalPosition.Max(shift, Lower(slots, run, beats, config, minimumLength) - slots[run.First].Lyric.Position);

        foreach (var run in runs)
        {
            if (run.Last + 1 >= slots.Count) continue;
            var last = slots[run.Last].Lyric;
            var next = slots[run.Last + 1].Lyric.Position;
            var start = FractionalPosition.Min(last.Position + shift, next);
            // Recheck after each retreat because crossing a tempo or meter boundary changes the gap.
            for (var i = 0; i < 8; i++)
            {
                var latest = LyricPhraseSpacing.EndLimit(start, next, beats, config) - minimumLength;
                if (start <= latest) break;
                start = latest;
            }

            shift = FractionalPosition.Min(shift, start - last.Position);
        }

        foreach (var run in runs)
        {
            if (slots[run.First].Lyric.Position + shift < Lower(slots, run, beats, config, minimumLength))
                return null;
        }

        return shift;
    }

    /// <summary>The new timing of every selected syllable and the neighbour ends that follow, for <paramref name="shift" />.</summary>
    public static Plan Build(IList<LyricPhrase> phrases, IEnumerable<LyricEvent> members, FractionalPosition shift,
        IList<BeatMarker> beats, AppConfig config, FractionalPosition minimumLength)
    {
        if (shift == FractionalPosition.Zero) return Plan.Empty;
        var (slots, runs) = Layout(phrases, members);
        var moves = new List<Move>();
        var neighbours = new List<NeighbourEnd>();
        foreach (var run in runs)
        {
            for (var i = run.First; i <= run.Last; i++)
            {
                var lyric = slots[i].Lyric;
                var position = lyric.Position + shift;
                var end = lyric.EndPosition + shift;
                if (i == run.Last && run.Last + 1 < slots.Count)
                {
                    var next = slots[run.Last + 1];
                    var limit = LyricPhraseSpacing.EndLimit(position, next.Lyric.Position, beats, config);
                    var fills = ReferenceEquals(next.Phrase, slots[i].Phrase) && !lyric.IsPhraseEnd && !lyric.IsSustainShortened;
                    end = FractionalPosition.Min(fills ? limit : FractionalPosition.Max(end, position + minimumLength), limit);
                }

                moves.Add(new Move(lyric, position, end));
            }

            if (PreviousInLine(slots, run) is { } previous)
            {
                var first = slots[run.First].Lyric.Position + shift;
                neighbours.Add(new NeighbourEnd(previous, LyricPhraseSpacing.EndLimit(previous.Position, first, beats, config)));
            }
        }

        return new Plan(moves, neighbours);
    }

    /// <summary>
    ///     The undo actions for <paramref name="plan" />: one <see cref="MoveLyricAction" /> per syllable, the
    ///     neighbour ends, and the line's own start or end when the move takes its first or last syllable.
    ///     The syllables must still hold their ORIGINAL timing when this is called.
    /// </summary>
    public static List<IChartAction> Actions(IList<LyricPhrase> phrases, Plan plan)
    {
        var actions = new List<IChartAction>();
        foreach (var move in plan.Moves)
            actions.Add(new MoveLyricAction(move.Lyric, move.Lyric.Position, move.Lyric.EndPosition, move.Position, move.End));
        foreach (var neighbour in plan.NeighbourEnds)
            actions.Add(new ResizeLyricAction(neighbour.Lyric, neighbour.Lyric.EndPosition, neighbour.End, shortened: false));
        actions.AddRange(PhraseBounds(phrases, plan.Moves));
        return actions;
    }

    /// <summary>
    ///     Lines whose first or last syllable moves keep their own start and end with it: the start moves by
    ///     as much as the first syllable's start, the end by as much as the last syllable's end.
    /// </summary>
    public static IEnumerable<IChartAction> PhraseBounds(IList<LyricPhrase> phrases, IReadOnlyList<Move> moves)
    {
        foreach (var phrase in phrases)
        {
            if (phrase.Lyrics.Count == 0) continue;
            var start = phrase.Position;
            var end = phrase.EndPosition;
            foreach (var move in moves)
            {
                if (ReferenceEquals(move.Lyric, phrase.Lyrics[0])) start = phrase.Position + (move.Position - move.Lyric.Position);
                if (ReferenceEquals(move.Lyric, phrase.Lyrics[^1])) end = phrase.EndPosition + (move.End - move.Lyric.EndPosition);
            }

            if (start != phrase.Position || end != phrase.EndPosition)
                yield return new MoveLyricPhraseAction(phrase, phrase.Position, phrase.EndPosition, start, end);
        }
    }

    /// <summary>Writes <paramref name="plan" /> onto the live syllables, for the drag preview.</summary>
    public static void Apply(Plan plan)
    {
        foreach (var move in plan.Moves)
        {
            move.Lyric.Position = move.Position;
            move.Lyric.EndPosition = move.End;
        }

        foreach (var neighbour in plan.NeighbourEnds) neighbour.Lyric.EndPosition = neighbour.End;
    }

    private static FractionalPosition Lower(List<Slot> slots, Run run, IList<BeatMarker> beats, AppConfig config,
        FractionalPosition minimumLength)
    {
        if (run.First == 0) return FractionalPosition.Zero;
        var prev = slots[run.First - 1].Lyric;
        var floor = PreviousInLine(slots, run) != null
            ? prev.Position + minimumLength
            : FractionalPosition.Max(prev.Position, prev.EndPosition);
        return FractionalPosition.Max(FractionalPosition.Zero, floor + ChartSpacingEnforcer.GetMinDistance(prev.Position, beats, config));
    }

    private static LyricEvent? PreviousInLine(List<Slot> slots, Run run)
    {
        if (run.First == 0) return null;
        var prev = slots[run.First - 1];
        return ReferenceEquals(prev.Phrase, slots[run.First].Phrase) && !prev.Lyric.IsPhraseEnd ? prev.Lyric : null;
    }

    private static (List<Slot> Slots, List<Run> Runs) Layout(IList<LyricPhrase> phrases, IEnumerable<LyricEvent> members)
    {
        var selected = new HashSet<LyricEvent>(members, ReferenceEqualityComparer.Instance);
        var slots = new List<Slot>();
        foreach (var phrase in phrases)
        {
            foreach (var lyric in phrase.Lyrics) slots.Add(new Slot(lyric, phrase));
        }

        var runs = new List<Run>();
        var start = -1;
        for (var i = 0; i <= slots.Count; i++)
        {
            var inside = i < slots.Count && selected.Contains(slots[i].Lyric);
            if (inside && start < 0) start = i;
            if (inside || start < 0) continue;
            runs.Add(new Run(start, i - 1));
            start = -1;
        }

        return (slots, runs);
    }
}
