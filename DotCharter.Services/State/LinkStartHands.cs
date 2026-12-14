using DotCharter.Core.Linking;

namespace DotCharter.Services.State;

/// <summary>
///     The fret-hand position each placement starts with. A placement that stores no anchor at its
///     start inherits the hand from the last anchor before it, which lies outside every copy. An
///     anchor added between two placements (at a run's end beat or after it) moves that inherited
///     hand for the next placement without touching anything inside a copy. The reconciler
///     stores the hand the placement had at its start, so the edit stays outside the link and
///     nothing is copied.
/// </summary>
internal static class LinkStartHands
{
    /// <summary>The hand in effect at <paramref name="placement" />'s start on its arrangement's
    /// hardest level; null when no anchor is in effect there.</summary>
    public static StartHand? Read(LinkPlacement placement)
    {
        if (Hardest(placement) is not { } level) return null;
        FretAnchor? inEffect = null;
        foreach (var anchor in level.Anchors)
        {
            if (anchor.Position > placement.Position) continue;
            if (inEffect == null || anchor.Position > inEffect.Position) inEffect = anchor;
        }

        return inEffect == null ? null : new StartHand(inEffect.Fret, inEffect.Width, inEffect.Position == placement.Position);
    }

    /// <summary>
    ///     A copy step that stores <paramref name="before" /> at the placement's start, or null when
    ///     nothing moved the hand there, or when the start stored its own anchor before (removing or
    ///     changing that one is an edit inside the copy, and is propagated as usual).
    /// </summary>
    public static LinkedRunCopy? PlanPin(LinkPlacement placement, StartHand? before)
    {
        if (before is not { Stored: false } hand || Hardest(placement) is not { } level) return null;
        if (Read(placement) is { } now && now.Fret == hand.Fret && now.Width == hand.Width) return null;
        return LinkedRunCopier.PlanStartAnchor(placement.Arrangement!, level, placement.Position,
            new FretAnchor(placement.Position, hand.Fret, hand.Width));
    }

    private static ChartLevel? Hardest(LinkPlacement placement) =>
        placement.Arrangement?.Levels.MaxBy(l => l.DifficultyIndex);
}

/// <summary>A fret-hand position at a placement's start; <paramref name="Stored" /> when an anchor sits exactly there.</summary>
internal readonly record struct StartHand(int Fret, int Width, bool Stored);
