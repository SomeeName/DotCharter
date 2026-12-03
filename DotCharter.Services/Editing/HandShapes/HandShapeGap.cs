using DotCharter.Core.Linking;

namespace DotCharter.Services.Editing.HandShapes;

/// <summary>
///     THE gap a hand shape leaves before the next attacked note or chord, shared by the D15
///     check (<c>HandShapeGapRule</c>) and Tools ▸ Improve Chart's hand-shape lengths, so the pass
///     never produces a shape the check reports. Gaps are measured in grid beats; a minimum note
///     distance set in milliseconds is converted at the shape start, so it depends on tempo.
///     <para>
///         A shape TOUCHES the next attack when it ends on it or closer to it than the user's
///         minimum note distance setting (<c>ChartSpacingEnforcer.SpacingGapOf</c>, 1/64 measure by
///         default), the same gap the spacing clean-up (<c>ChartSpacingEnforcer</c>) parks shapes
///         at, so a shape it spaced is never reported. The finding's fix and Tools ▸ Improve Chart
///         trim to this gap, and the Guitar Pro import ends its shapes there. A held chord gets no
///         larger gap.
///     </para>
///     <para>
///         An ATTACK is a note or chord the player strikes. A note that only continues a linked
///         note on its string (the previous event on that string has <c>LinkNext</c>) is not one; a
///         chord is one as long as one of its strings is struck anew. Built once per level; it reads
///         note and chord positions only, so changing a shape's end never invalidates it.
///     </para>
/// </summary>
public sealed class HandShapeGap
{
    private readonly FractionalPosition[] _attacks;
    private readonly FractionalPosition[] _sounds;
    private readonly IList<BeatMarker> _beats;
    private readonly SpacingGap _spacing;

    private HandShapeGap(FractionalPosition[] attacks, FractionalPosition[] sounds, IList<BeatMarker> beats, SpacingGap spacing)
    {
        _attacks = attacks;
        _sounds = sounds;
        _beats = beats;
        _spacing = spacing;
    }

    /// <summary>The gaps of <paramref name="level" /> under the minimum note distance
    /// <paramref name="spacing" /> (the app's setting, <c>ChartSpacingEnforcer.SpacingGapOf</c>).</summary>
    public static HandShapeGap For(ChartLevel level, IList<BeatMarker> beats, SpacingGap spacing)
    {
        var continuations = Continuations(level);
        var attacks = new List<FractionalPosition>(level.Notes.Count + level.Chords.Count);
        foreach (var note in level.Notes)
        {
            if (!continuations.Contains(note)) attacks.Add(note.Position);
        }

        foreach (var chord in level.Chords)
        {
            if (chord.ChordNotes.Count == 0 || chord.ChordNotes.Any(n => !continuations.Contains(n)))
                attacks.Add(chord.Position);
        }

        attacks.Sort();
        FractionalPosition[] sounds = [.. level.Notes.Select(n => n.Position).Concat(level.Chords.Select(c => c.Position)).Order()];
        return new HandShapeGap([.. attacks], sounds, beats, spacing);
    }

    /// <summary>The first attack at or after <paramref name="position" />, or null.</summary>
    public FractionalPosition? NextAttackFrom(FractionalPosition position)
    {
        var at = LowerBound(_attacks, position);
        return at < _attacks.Length ? _attacks[at] : null;
    }

    /// <summary>
    ///     The gap <paramref name="shape" /> must leave before the next attack: the minimum note
    ///     distance, measured at the shape's start (where <c>ChartSpacingEnforcer</c> measures it).
    /// </summary>
    public FractionalPosition RequiredGap(HandShape shape) => _spacing.At(shape.Position, _beats);

    /// <summary>Whether the next attack at or after the shape's end comes on it or before the gap is over.</summary>
    public bool IsTooClose(HandShape shape) =>
        shape.EndPosition > shape.Position && NextAttackFrom(shape.EndPosition) is { } next &&
        (next == shape.EndPosition || next < shape.EndPosition + RequiredGap(shape));

    /// <summary>The last note or chord position in <c>[start, end)</c>, or null when there is none.</summary>
    public FractionalPosition? LastSoundIn(FractionalPosition start, FractionalPosition end)
    {
        var at = LowerBound(_sounds, end) - 1;
        return at >= 0 && _sounds[at] >= start ? _sounds[at] : null;
    }

    /// <summary>
    ///     Shortens the shape until it leaves the gap before the first attack after it. It never
    ///     moves the end onto or before a note or chord the shape covered when called, nor onto its
    ///     start: a shape that cannot leave the gap keeps its end, so a trim never leaves a sound that
    ///     was inside the shape outside it. Returns whether the end moved.
    /// </summary>
    public bool TrimToGap(HandShape shape)
    {
        if (!IsTooClose(shape)) return false;
        var floor = LastSoundIn(shape.Position, shape.EndPosition) ?? shape.Position;
        var latest = NextAttackFrom(shape.EndPosition)!.Value - RequiredGap(shape);
        if (latest <= floor || latest >= shape.EndPosition) return false;
        shape.EndPosition = latest;
        return true;
    }

    /// <summary>Every note and chord note that only continues the linked event before it on its string.</summary>
    private static HashSet<object> Continuations(ChartLevel level)
    {
        var events = new List<(int String, FractionalPosition Position, bool LinkNext, object Owner)>();
        foreach (var note in level.Notes) events.Add((note.StringIndex, note.Position, note.LinkNext, note));
        foreach (var chord in level.Chords)
        {
            foreach (var n in chord.ChordNotes) events.Add((n.StringIndex, chord.Position, n.LinkNext, n));
        }

        events.Sort((a, b) => a.String != b.String ? a.String.CompareTo(b.String) : a.Position.CompareTo(b.Position));
        var continuations = new HashSet<object>(ReferenceEqualityComparer.Instance);
        for (var i = 1; i < events.Count; i++)
        {
            if (events[i - 1].String == events[i].String && events[i - 1].LinkNext) continuations.Add(events[i].Owner);
        }

        return continuations;
    }

    /// <summary>First index whose value is at or after <paramref name="value" />.</summary>
    private static int LowerBound(FractionalPosition[] sorted, FractionalPosition value)
    {
        int lo = 0, hi = sorted.Length;
        while (lo < hi)
        {
            var mid = (lo + hi) >> 1;
            if (sorted[mid].CompareTo(value) < 0) lo = mid + 1;
            else hi = mid;
        }

        return lo;
    }
}
