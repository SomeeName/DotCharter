using System.Collections.ObjectModel;
using System.ComponentModel;
using DotCharter.Core.Domain.Project;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>Keeps the export dialog's arrangement rows in step with the project.</summary>
internal static class RocksmithExportRows
{
    /// <summary>
    ///     One row per instrumental arrangement; <paramref name="ticks" /> keeps the user's choices, by name (names are not unique).
    ///     Returns whether the project has any lyrics, so the dialog can offer vocals.
    /// </summary>
    public static bool Refresh(ObservableCollection<ExportArrangementRow> rows, ChartProject project,
        IReadOnlyDictionary<string, bool>? ticks, PropertyChangedEventHandler onRowChanged)
    {
        foreach (var row in rows) row.PropertyChanged -= onRowChanged;
        rows.Clear();
        foreach (var a in project.Arrangements.Where(a => a.ArrangementType != ArrangementType.Vocal))
        {
            var row = RocksmithExportSupport.ArrangementRow(a, ticks);
            row.PropertyChanged += onRowChanged;
            rows.Add(row);
        }

        return project.VocalTracks.Any(t => t.Phrases.Any(p => p.Lyrics.Count > 0));
    }
}
