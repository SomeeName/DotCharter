namespace DotCharter.Services.Editing.FretAnchors;

/// <summary>
///     The generator's last pass over its anchors, so auto FHP trips none of D124 to D127: an FHP under which a
///     ring-and-pinky run plays while the hand sits too low moves onto the passage's lowest note
///     (<see cref="FingerRuns" />, the D124 fix), then every FHP change that does nothing for the hand goes
///     (<see cref="FhpRedundancy" />, the D125 to D127 fixes: a repeat however far from the FHP it repeats, a width the sounds do not need, a one-fret move
///     straight back). Both are the Issues tab's own fixes, planned with no phrases: the generator places no phrase
///     FHPs (E06 restates them).
/// </summary>
internal static class FhpTidyPass
{
    public static void Apply(List<FretAnchor> anchors, ChartLevel level, int capo)
    {
        // One fix at a time, then look again: a fix changes what its neighbours mean. Every fix removes an anchor or
        // settles one for good, so the count bounds the loop.
        for (var round = 0; round <= anchors.Count * 2; round++)
        {
            if (!FixOne(anchors, level, capo)) return;
        }
    }

    private static bool FixOne(List<FretAnchor> anchors, ChartLevel level, int capo)
    {
        foreach (var run in FingerRuns.Find(level, anchors))
        {
            if (FingerRuns.Plan(level, anchors, [], run, capo) is var (removed, change)) return Apply(anchors, removed, change);
        }

        if (FhpRedundancy.Find(level, anchors, [], double.MaxValue) is [var finding, ..])
        {
            var (removed, change) = FhpRedundancy.Plan(level, anchors, [], finding);
            return Apply(anchors, removed, change);
        }

        return false;
    }

    private static bool Apply(List<FretAnchor> anchors, List<FretAnchor> removed, (FretAnchor Old, FretAnchor New)? change)
    {
        var count = anchors.RemoveAll(removed.Contains);
        if (change is not var (old, now)) return count > 0;
        old.CopyFrom(now);
        return true;
    }
}
