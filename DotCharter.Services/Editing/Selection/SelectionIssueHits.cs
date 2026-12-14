namespace DotCharter.Services.Editing.Selection;

/// <summary>
///     Issues that back-reference something in the current selection.
///     <para>
///         Materialized ONCE per notification and read by all five bound
///         properties; an iterator per property would be five passes of
///         Issues × Selection per recompute, with <c>List.Contains</c> as the
///         membership test, and <c>HasSelectionIssues</c> would re-run the
///         whole enumeration a second time to read one count. The selection
///         goes into one reference set first, so the pass is O(Issues +
///         Selection) rather than O(Issues × Selection).
///     </para>
/// </summary>
public sealed class SelectionIssueHits
{
    private List<ArrangementIssue>? _hits;

    /// <summary>The memoized hits, computed on the first read after <see cref="Invalidate" />.</summary>
    public IReadOnlyList<ArrangementIssue> Read(IEnumerable<GuitarNote> notes, IEnumerable<Chord> chords,
        IEnumerable<HandShape> handShapes, IEnumerable<ArrangementIssue> issues)
    {
        if (_hits != null) return _hits;

        var selected = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var note in notes) selected.Add(note);
        foreach (var chord in chords) selected.Add(chord);
        foreach (var handShape in handShapes) selected.Add(handShape);

        var hits = new List<ArrangementIssue>();
        if (selected.Count > 0)
        {
            foreach (var issue in issues)
            {
                var hit = (issue.Note != null && selected.Contains(issue.Note))
                          || (issue.Chord != null && selected.Contains(issue.Chord))
                          || (issue.HandShape != null && selected.Contains(issue.HandShape));
                if (hit) hits.Add(issue);
            }
        }

        return _hits = hits;
    }

    /// <summary>Drops the memo: the selection or the issue list changed. The ONE clear site.</summary>
    public void Invalidate() => _hits = null;
}
