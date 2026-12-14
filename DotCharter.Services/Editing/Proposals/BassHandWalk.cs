using DotCharter.Services.Editing.Anchors;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     How a bass player's fretting hand moves through a range, for <see cref="ChartPlayabilityScorer" />'s bass mode.
///     The hand plays one finger per fret, so it covers four frets from the index finger
///     (<see cref="AnchorWidening.ShownFinger" /> at width 4). Of all the ways the hand can play the range, the walk takes
///     the cheapest one, costed like the score: <see cref="ChartPlayabilityScorer.ShiftWeight" /> per shift plus the frets
///     moved. The hand rules:
///     <list type="bullet">
///         <item>a slapped note is played by the index finger, so the hand has to put the index on it;</item>
///         <item>a popped note the hand cannot reach goes under the ring finger, two frets up from where a slap would be;</item>
///         <item>a chord wider than the hand puts the index on its lowest fret;</item>
///         <item>a slide keeps its finger, so the hand travels with it and lands where the slide ends, at no cost;</item>
///         <item>
///             an FHP in the chart puts the hand there, and the hand stays there for the next sound when its four frets
///             reach it. So a proposal's FHPs are scored by the shifts they cause, and an FHP that doesn't reach the next
///             sound costs a shift there and another one away.
///         </item>
///     </list>
///     Open strings and frets at or below the capo do not move the hand.
///     The search is a shortest path: each sound has at most four places for the hand (the frets that let it reach the
///     sound), so the work grows with the number of sounds times sixteen, and ties go to the lower fret, so the result is
///     always the same.
/// </summary>
internal static class BassHandWalk
{
    // The hand before any sound when no FHP sits before the range: its first placement costs nothing.
    private const int Free = int.MinValue;

    /// <summary>How often the hand moves inside the range, and by how many frets in all, on the cheapest way through.</summary>
    public static (int Shifts, int Moved) Movement(Arrangement scratch, ChartLevel level, FractionalPosition start,
        Func<FractionalPosition, bool> inside)
    {
        var sounds = Sounds(scratch, level, inside);
        var anchors = level.Anchors.Where(a => inside(a.Position)).OrderBy(a => a.Position).ToList();
        var before = level.Anchors.Where(a => a.Position < start).MaxBy(a => a.Position);
        var paths = new SortedDictionary<int, Path> { [before?.Fret ?? Free] = default };
        var next = 0;
        foreach (var sound in sounds)
        {
            var pinned = false;
            for (; next < anchors.Count && anchors[next].Position <= sound.At; next++)
            {
                var fret = anchors[next].Fret;
                paths = new SortedDictionary<int, Path> { [fret] = Cheapest(paths.Select(p => p.Value.MoveTo(p.Key, fret))) };
                pinned = true;
            }

            paths = Step(paths, sound, pinned);
        }

        var best = Cheapest(paths.Values);
        return (best.Shifts, best.Moved);
    }

    // Every place the hand can be after this sound, each with the cheapest way there.
    private static SortedDictionary<int, Path> Step(SortedDictionary<int, Path> paths, Sound sound, bool pinned)
    {
        var after = new SortedDictionary<int, Path>();
        foreach (var (hand, path) in paths)
        {
            foreach (var place in Places(hand, sound, pinned))
            {
                var moved = path.MoveTo(hand, place);
                var landed = sound.SlideFrom is { } from && sound.SlideTo is { } to
                    ? to - (AnchorWidening.ShownFinger(from, place, HandModel.HandWidth) - 1)
                    : place;
                if (!after.TryGetValue(landed, out var known) || moved.CheaperThan(known)) after[landed] = moved;
            }
        }

        return after;
    }

    // Where the index finger can be for this sound, coming from `hand`; lowest fret first.
    private static IEnumerable<int> Places(int hand, Sound sound, bool pinned)
    {
        var reaches = hand != Free && Covers(hand, sound.Low, sound.High);
        if (sound.Slap) return [sound.Low];
        if (reaches && (pinned || sound.Pop)) return [hand];
        if (sound.Pop) return [Math.Max(1, sound.High - 2)];
        if (sound.High - sound.Low >= HandModel.HandWidth) return [sound.Low];
        var lowest = Math.Max(1, sound.High - (HandModel.HandWidth - 1));
        return Enumerable.Range(lowest, sound.Low - lowest + 1);
    }

    private static Path Cheapest(IEnumerable<Path> paths) => paths.Aggregate((best, p) => p.CheaperThan(best) ? p : best);

    private static bool Covers(int hand, int low, int high) =>
        AnchorWidening.ShownFinger(low, hand, HandModel.HandWidth) == 1 + low - hand && AnchorWidening.ShownFinger(high, hand, HandModel.HandWidth) == 1 + high - hand;

    // Fretted notes and chords in order, one entry per position.
    private static List<Sound> Sounds(Arrangement scratch, ChartLevel level, Func<FractionalPosition, bool> inside)
    {
        var capo = Math.Max(0, scratch.Capo);
        var templates = scratch.ChordTemplates.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        var notes = level.Notes.Where(n => inside(n.Position) && n.Fret > capo)
            .Select(n => (n.Position, n.Fret, Slide: Slide(n.SlideTo, n.UnpitchedSlide, capo), n.BassPicking));
        var chordNotes = level.Chords.Where(c => inside(c.Position) && templates.ContainsKey(c.TemplateId))
            .SelectMany(c => templates[c.TemplateId].Frets.Where(f => f.Value > capo).Select(f =>
            {
                var played = c.ChordNotes.FirstOrDefault(n => n.StringIndex == f.Key);
                return (c.Position, Fret: f.Value, Slide: Slide(played?.SlideTo, played?.UnpitchedSlide == true, capo),
                    BassPicking: played?.BassPicking ?? BassPickingType.None);
            }));
        return [.. notes.Concat(chordNotes).GroupBy(s => s.Position).OrderBy(g => g.Key).Select(g =>
        {
            var slid = g.FirstOrDefault(s => s.Slide is not null);
            return new Sound(g.Key, g.Min(s => s.Fret), g.Max(s => s.Fret), g.Any(s => s.BassPicking == BassPickingType.Slap),
                g.Any(s => s.BassPicking == BassPickingType.Pop), slid.Slide is null ? null : slid.Fret, slid.Slide);
        })];
    }

    // A pitched slide to a fretted note: the finger stays down and lands there. An unpitched slide lets go.
    private static int? Slide(int? to, bool unpitched, int capo) => !unpitched && to is { } fret && fret > capo ? fret : null;

    private readonly record struct Sound(FractionalPosition At, int Low, int High, bool Slap, bool Pop, int? SlideFrom, int? SlideTo);

    // One way through so far: its shifts and frets moved, compared by the score they add.
    private readonly record struct Path(int Shifts, int Moved)
    {
        private double Cost => (ChartPlayabilityScorer.ShiftWeight * Shifts) + Moved;

        public Path MoveTo(int from, int to) => from == Free || from == to ? this : new Path(Shifts + 1, Moved + Math.Abs(to - from));

        public bool CheaperThan(Path other) => Cost < other.Cost || (Cost == other.Cost && (Shifts, Moved).CompareTo((other.Shifts, other.Moved)) < 0);
    }
}
