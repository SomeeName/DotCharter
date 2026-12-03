using CommunityToolkit.Mvvm.ComponentModel;

namespace DotCharter.UI.ViewModels.Editor.Inspector;

/// <summary>
/// The finding the Issues tab's Fixes card shows: the one the charter last jumped to, exposed as
///     <c>InspectorIssuesViewModel.IssueDetail</c>. Like the fix menu (<see cref="IssueFixViewModel" />) it holds a
///     finding, not a selection: a recompute keeps it while the same finding stands and drops it once it is gone.
/// </summary>
public sealed class IssueDetailViewModel : ObservableObject
{
    private ArrangementIssue? _issue;

    /// <summary>The finding on the card, or null.</summary>
    public ArrangementIssue? Issue => _issue;

    /// <summary>True while a finding is on the card.</summary>
    public bool HasIssue => _issue != null;

    /// <summary>Shows <paramref name="issue" /> on the card; null clears it.</summary>
    public void Offer(ArrangementIssue? issue)
    {
        _issue = issue;
        OnPropertyChanged(string.Empty);
    }

    /// <summary>After a recompute: keep the finding while the same one stands, else clear the card.</summary>
    public void Refresh(IReadOnlyList<ArrangementIssue> issues)
    {
        if (_issue is not { } shown) return;
        Offer(issues.FirstOrDefault(i => i.Type == shown.Type && i.TimeMs == shown.TimeMs
                                         && ReferenceEquals(i.Note, shown.Note) && ReferenceEquals(i.Chord, shown.Chord)
                                         && ReferenceEquals(i.HandShape, shown.HandShape) && ReferenceEquals(i.Anchor, shown.Anchor)));
    }
}
