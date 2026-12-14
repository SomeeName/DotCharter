using DotCharter.Core.Domain.Project;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Dialogs;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>Builds the Tabs list lines for a project: one per stored tab, or the old linked file when nothing is stored.</summary>
internal static class StoredTabRows
{
    public static List<StoredTabRow> Build(ChartProject project, ILocalizationService localization, Action<string> deleteOld)
    {
        var rows = new List<StoredTabRow>();
        foreach (var tab in project.StoredTabs.Where(t => t.Newest != null))
        {
            var id = tab.Id;
            var usedBy = string.Join(", ", project.TabLinks.Where(l => l.TabId == id).Select(l => $"{project.Arrangements.FirstOrDefault(a => a.Id == l.ArrangementId)?.Name ?? "?"} v{l.Version}"));
            ICommand delete = new RelayCommand(() => deleteOld(id));
            rows.Add(new StoredTabRow(localization.Format("Dialog_SongMetadata_TabRow", tab.FileName, tab.Versions.Count, tab.Newest!.Number),
                usedBy.Length == 0 ? "" : localization.Format("Dialog_SongMetadata_TabUsedBy", usedBy), delete));
        }

        if (rows.Count == 0 && project.GpSourceFile.Length > 0)
            rows.Add(new StoredTabRow(localization.Format("Dialog_SongMetadata_TabExternal", Path.GetFileName(project.GpSourceFile)), "", null));
        return rows;
    }
}
