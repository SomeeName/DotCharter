namespace DotCharter.Services.Editing.Selection;

/// <summary>The tri-state fold the inspector's chips read: one shared value, or null for mixed.</summary>
public static class TriState
{
    // Returns the shared value if every item agrees, null otherwise.
    // Lets the inspector chips show indeterminate when a multi-
    // selection has heterogeneous values for a flag (all-true → true,
    // all-false → false, mixed → null → chip renders :indeterminate).
    // A plain type so the tri-state projection is unit-testable without the
    // full inspector view-model graph (see NoteTechniqueChipBehaviorTests).
    public static bool? AllSame<T>(IEnumerable<T> items, Func<T, bool> getter)
    {
        bool? acc = null;
        foreach (var it in items)
        {
            var v = getter(it);
            if (acc == null) acc = v;
            else if (acc.Value != v) return null;
        }
        return acc;
    }
}
