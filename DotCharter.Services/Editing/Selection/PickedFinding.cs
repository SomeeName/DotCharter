namespace DotCharter.Services.Editing.Selection;

/// <summary>
///     Keeps the finding a user picked in the inspector's list across a refresh of that list.
///     A finding is the same one when its rule (type and English sentence) and its target match; its
///     index, its count and its folded detail change with every edit and say nothing about identity.
/// </summary>
public static class PickedFinding
{
    /// <summary>
    ///     The index of the row to show picked: the one matching <paramref name="picked" /> by rule and
    ///     target, else the first one with the same rule, else 0; -1 when there are no rows.
    /// </summary>
    /// <param name="rows">The refreshed rows.</param>
    /// <param name="picked">The finding the user picked before the refresh, or null.</param>
    /// <param name="source">The finding a row stands for (the first one it folds), or null.</param>
    public static int IndexOf<T>(IReadOnlyList<T> rows, ArrangementIssue? picked, Func<T, ArrangementIssue?> source)
    {
        if (rows.Count == 0) return -1;
        if (picked is null) return 0;

        var sameRule = -1;
        for (var i = 0; i < rows.Count; i++)
        {
            if (source(rows[i]) is not { } issue || issue.Type != picked.Type || issue.Message != picked.Message) continue;
            if (SameTarget(issue, picked)) return i;
            if (sameRule < 0) sameRule = i;
        }

        return Math.Max(sameRule, 0);
    }

    private static bool SameTarget(ArrangementIssue a, ArrangementIssue b) =>
        ReferenceEquals(a.Note, b.Note) && ReferenceEquals(a.Chord, b.Chord) && ReferenceEquals(a.HandShape, b.HandShape);
}
