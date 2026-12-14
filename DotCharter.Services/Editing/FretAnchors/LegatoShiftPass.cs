namespace DotCharter.Services.Editing.FretAnchors;

/// <summary>
///     The generator's word on legato notes (D53): the hand cannot move between a picked note and the hammer-on
///     or pull-off struck from it, so no generated FHP change may land on one. For each that does, in this order:
///     <list type="number">
///         <item>the picked note before the legato run fits the new FHP: the change moves onto that picked note;</item>
///         <item>the FHP before it already holds the legato run: the change moves past the run, onto the next picked
///         sound (or goes, when the next FHP comes first);</item>
///         <item>the FHP before it can widen to hold its own sounds and the run, up to <see cref="MaxWidth" /> frets: it
///         widens, and the change moves past the run as above.</item>
///     </list>
///     When none of these works the change stays where it is, and D53 reports it.
/// </summary>
internal static class LegatoShiftPass
{
    /// <summary>The widest FHP this pass makes: the four-fret hand plus a one-fret stretch.</summary>
    private const int MaxWidth = 5;

    private const int BaseWidth = 4;

    private sealed record Sound(FractionalPosition Position, List<int> Frets, bool Legato);

    public static void Apply(List<FretAnchor> anchors, ChartLevel level)
    {
        if (anchors.Count < 2) return;
        var sounds = Sounds(level);
        // Every fix removes an anchor or moves one past a legato run for good, so the count bounds the loop.
        for (var round = 0; round <= anchors.Count * 2; round++)
        {
            if (!FixOne(anchors, level, sounds)) return;
        }
    }

    private static bool FixOne(List<FretAnchor> anchors, ChartLevel level, List<Sound> sounds)
    {
        for (var i = 1; i < anchors.Count; i++)
        {
            var previous = anchors[i - 1];
            var anchor = anchors[i];
            if (previous.Fret == anchor.Fret || !IsShiftOnLegato(level, sounds, anchor)) continue;
            var at = sounds.FindIndex(s => s.Position == anchor.Position);
            var picked = at;
            while (picked >= 0 && sounds[picked].Legato) picked--;
            var after = at;
            while (after < sounds.Count && sounds[after].Legato) after++;
            var nextAnchor = i + 1 < anchors.Count ? anchors[i + 1] : null;

            // 1. Onto the picked note, when it and the legato notes up to the change fit the new FHP.
            if (picked >= 0 && sounds[picked].Position >= previous.Position
                && Range(sounds, picked, at).All(s => Holds(anchor.Fret, anchor.Width, s)))
            {
                var moved = new FretAnchor(sounds[picked].Position, anchor.Fret, anchor.Width);
                anchors.RemoveAt(i);
                if (moved.Position == previous.Position) anchors[i - 1] = moved;
                else anchors.Insert(i, moved);
                return true;
            }

            var run = Range(sounds, at, after).ToList();
            // 2. Past the run, when the FHP before it already holds the run.
            if (run.All(s => Holds(previous.Fret, previous.Width, s))) return MovePastRun(anchors, i, sounds, after, nextAnchor);

            // 3. Widen the FHP before it over its own sounds and the run.
            var governed = sounds.Where(s => s.Position >= previous.Position && s.Position < anchor.Position).Concat(run)
                .SelectMany(s => s.Frets).ToList();
            if (governed.Count == 0) continue;
            int lo = governed.Min(), hi = governed.Max();
            if (hi - lo + 1 > MaxWidth) continue;
            anchors[i - 1] = new FretAnchor(previous.Position, lo, Math.Max(BaseWidth, hi - lo + 1));
            return MovePastRun(anchors, i, sounds, after, nextAnchor);
        }

        return false;
    }

    // Moves the change at anchors[i] onto the first picked sound after the legato run, or drops it when the next FHP
    // (or the end of the chart) comes first.
    private static bool MovePastRun(List<FretAnchor> anchors, int i, List<Sound> sounds, int after, FretAnchor? nextAnchor)
    {
        var anchor = anchors[i];
        anchors.RemoveAt(i);
        if (after >= sounds.Count || (nextAnchor != null && nextAnchor.Position <= sounds[after].Position)) return true;
        anchors.Insert(i, new FretAnchor(sounds[after].Position, anchor.Fret, anchor.Width));
        return true;
    }

    private static IEnumerable<Sound> Range(List<Sound> sounds, int from, int to)
    {
        for (var k = Math.Max(0, from); k < to && k < sounds.Count; k++) yield return sounds[k];
    }

    // The D53 condition (FhpPlacement.IsShiftOnHammerOn), for pull-offs too: every note on the FHP's spot is legato
    // and struck from an earlier note on its string, with no chord there.
    private static bool IsShiftOnLegato(ChartLevel level, List<Sound> sounds, FretAnchor anchor)
    {
        if (sounds.FirstOrDefault(s => s.Position == anchor.Position) is not { Legato: true }) return false;
        if (level.Chords.Any(c => c.Position == anchor.Position)) return false;
        return level.Notes.Where(n => n.Position == anchor.Position)
            .All(target => level.Notes.Any(n => n.StringIndex == target.StringIndex && n.Position < target.Position));
    }

    private static bool Holds(int fret, int width, Sound sound)
    {
        var top = fret + Math.Max(BaseWidth, width) - 1;
        return sound.Frets.All(f => f >= fret && f <= top);
    }

    private static List<Sound> Sounds(ChartLevel level)
    {
        var parts = new List<(FractionalPosition At, int Fret, bool Legato, bool Chord)>();
        foreach (var n in level.Notes) parts.Add((n.Position, n.Hopo == HopoType.Tap ? 0 : n.Fret, IsLegato(n.Hopo), false));
        foreach (var c in level.Chords)
        {
            foreach (var cn in c.ChordNotes) parts.Add((c.Position, cn.Hopo == HopoType.Tap ? 0 : cn.Fret, false, true));
        }

        return
        [
            .. parts.GroupBy(p => p.At).OrderBy(g => g.Key)
                .Select(g => new Sound(g.Key, [.. g.Where(p => p.Fret > 0).Select(p => p.Fret)], g.All(p => p.Legato && !p.Chord)))
        ];
    }

    private static bool IsLegato(HopoType hopo) => hopo is HopoType.HammerOn or HopoType.PullOff;
}
