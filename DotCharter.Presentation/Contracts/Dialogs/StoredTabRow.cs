using System.Windows.Input;

namespace DotCharter.Presentation.Contracts.Dialogs;

/// <summary>One line of the Tabs list: a source file the project keeps, which arrangements read it, and the delete for old versions.</summary>
public sealed class StoredTabRow(string title, string usedBy, ICommand? deleteOldCommand)
{
    public string Title { get; } = title;

    public string UsedBy { get; } = usedBy;

    public bool HasUsedBy => UsedBy.Length > 0;

    /// <summary>Null for a file that is only linked by path (nothing stored, nothing to delete).</summary>
    public ICommand? DeleteOldCommand { get; } = deleteOldCommand;

    public bool CanDeleteOld => DeleteOldCommand != null;
}
