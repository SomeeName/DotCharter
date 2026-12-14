using DotCharter.Presentation.Contracts.Editor;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.ViewModels.Editor.Linking;
using DotCharter.UI.ViewModels.Panels;
using DotCharter.UI.ViewModels.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.UI;

/// <summary>
///     The inspector's tab view models, each resolved on its own and handed over in one piece, so the
///     inspector's constructor names only the services it works with. The last three are optional
///     so a test can build an inspector without the shell; their tab headers hide when they are absent.
/// </summary>
public sealed record InspectorTabs(
    ChordTemplateEditorViewModel ChordTemplateEditor,
    SongOverviewViewModel SongOverview,
    LyricsInspectorViewModel Lyrics,
    StemMixerViewModel StemMixer,
    AnnotationsInspectorViewModel Annotations,
    ExportReadinessViewModel ExportReadiness,
    InspectorIssuesViewModel Issues,
    HandShapeEditorViewModel HandShapeEditor,
    StringMaskViewModel StringMask,
    StemSeparationViewModel StemSeparation,
    ChartProposalsViewModel Proposals,
    PhraseCatalogViewModel? RiffLibrary = null,
    IShapePanelScreen? ChordShapes = null,
    LinkedMeasuresViewModel? LinkedMeasures = null);

/// <summary>Registers the inspector, its tabs, and the keyboard's reach into the chord panel's "Apply to" ladder.</summary>
internal static class InspectorComposition
{
    public static IServiceCollection AddInspector(this IServiceCollection services)
    {
        services.AddSingleton<AnnotationsInspectorViewModel>();
        services.AddSingleton<ExportReadinessViewModel>();
        services.AddSingleton<InspectorIssuesViewModel>();
        services.AddSingleton<HandShapeEditorViewModel>();
        services.AddSingleton<StringMaskViewModel>();
        services.AddSingleton<SoundSectionsViewModel>();
        services.AddSingleton<InspectorTabs>();
        services.AddSingleton<IChordTechniqueReach>(TechniqueReach);
        return services.AddSingleton<InspectorViewModel>();
    }

    /// <summary>The keyboard's editing verbs, whose technique keys reach the ladder whether or not an inspector was built.</summary>
    public static IServiceCollection AddHighwayEditing(this IServiceCollection services) =>
        services.AddSingleton<IHighwayEditingService>(sp =>
        {
            var highway = ActivatorUtilities.CreateInstance<HighwayEditingService>(sp);
            highway.TechniqueReach = sp.GetRequiredService<IChordTechniqueReach>();
            return highway;
        });

    /// <summary>
    ///     A technique key reaches what a click on the same technique would, whether or not an inspector was
    ///     ever built. The chord panel and the editor are looked up on the first key that needs them: the
    ///     highway service is built before them, and a key with no chord scope must not build the panel.
    /// </summary>
    private static ChordTechniqueKeyboardReach TechniqueReach(IServiceProvider sp)
    {
        var sections = sp.GetRequiredService<SoundSectionsViewModel>();
        var state = sp.GetRequiredService<ProjectState>();
        var panel = new Lazy<ChordTemplateEditorViewModel>(sp.GetRequiredService<ChordTemplateEditorViewModel>);
        var editor = new Lazy<ChartEditorViewModel>(sp.GetRequiredService<ChartEditorViewModel>);
        return new ChordTechniqueKeyboardReach(
            () => sections.HasChordScope && panel.Value.TechniqueTargets() is { IsSelection: false } targets ? targets : null,
            () => sections.HasChordScope && panel.Value.Preview.IsHostShown,
            () => editor.Value.Selection.SelectedChords,
            chords => state.SetMessage(panel.Value.Ladder.DescribeTechnique(chords)));
    }
}
