using DotCharter.UI.Views.Shell;
using DotCharter.Tone.UI.ViewModels.Shell;

namespace DotCharter.UI.ViewModels.Editor;

/// <summary>
///     The Song tab: the project's sections, tones and phrases. The song's own details (title, artist,
///     album, year, key) are set on import and in File ▸ Song metadata…, not here.
/// </summary>
public partial class SongOverviewViewModel : ViewModelBase
{
    private readonly ProjectState _projectState;

    /// <summary>The Song tab; a section's or tone's place jumps through the editor's deliberate seek.</summary>
    public SongOverviewViewModel(ProjectState projectState, IHistoryService historyService, IAppLogger logger,
        ILocalizationService localization, IChartEditorSurface editor)
    {
        _projectState = projectState;
        SectionsPanel = new MarkerGroupsViewModel(MarkerKind.Section, () => _projectState.ActiveProject, editor.ExecuteSeek,
            historyService, localization, logger);
        TonesPanel = new MarkerGroupsViewModel(MarkerKind.Tone, () => _projectState.ActiveProject, editor.ExecuteSeek,
            historyService, localization, logger);
        StartingTone = new StartingToneChoice(_projectState, historyService, () => TonesPanel.Groups.Select(g => g.Name));

        _projectState.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ProjectState.ActiveProject))
                SurfaceShowTiming.Measure(nameof(SongOverviewViewModel), Refresh);
        };
        historyService.HistoryChanged += Refresh;
        Refresh();
    }

    /// <summary>The Sections section: the project's sections, in the Phrases panel's shape.</summary>
    public MarkerGroupsViewModel SectionsPanel { get; }

    /// <summary>The Tones card's starting-tone chooser for the active arrangement.</summary>
    public StartingToneChoice StartingTone { get; }

    /// <summary>The Tones section: every tone the project defines or places.</summary>
    public MarkerGroupsViewModel TonesPanel { get; }

    /// <summary>
    ///     The Phrases section, in the same shape. Set once by the inspector that hosts this
    ///     pane; null where the pane stands alone, which then shows an empty section.
    /// </summary>
    public PhrasesInspectorViewModel? PhrasesPanel { get; set; }

    /// <summary>Re-reads the open project into this pane. A refresh only reads the model; it never writes an edit.</summary>
    public void Refresh()
    {
        SectionsPanel.Refresh();
        TonesPanel.Refresh();
        StartingTone.Refresh();
    }
}
