using CommunityToolkit.Mvvm.ComponentModel;

namespace DotCharter.Presentation.Contracts.Dialogs;

/// <summary>The Tabs list of the song details: the rows, and whether there are any.</summary>
public sealed class StoredTabsPart : ObservableObject
{
    private IReadOnlyList<StoredTabRow> _rows = [];

    public IReadOnlyList<StoredTabRow> Rows
    {
        get => _rows;
        private set
        {
            if (!SetProperty(ref _rows, value)) return;
            OnPropertyChanged(nameof(HasTabs));
            OnPropertyChanged(nameof(HasNoTabs));
        }
    }

    public bool HasTabs => _rows.Count > 0;

    public bool HasNoTabs => _rows.Count == 0;

    public void Set(IReadOnlyList<StoredTabRow> rows) => Rows = rows;
}
