using DotCharter.Core.Chords;
using DotCharter.Presentation.Contracts.Editor;
using DotCharter.Presentation.Dialogs;
using DotCharter.Services.Audio.Coordination;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Services.State;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Presentation.Screens.Editor;

/// <summary>The editor's panes: singletons, because the editor has one inspector and one chat pane.</summary>
public static class EditorModule
{
    public static void Register(IServiceCollection services)
    {
        services.AddSingleton<ShapesPanelParts>(sp => new ShapesPanelParts(sp.GetRequiredService<IChordShapePlacementService>(),
            sp.GetRequiredService<IEditorTransport>(), sp.GetRequiredService<IDialogs>())
        {
            Policy = sp.GetRequiredService<IChordNamingPolicy>(),
            Naming = arrangement => ChordNamingOptions.For(sp.GetRequiredService<IConfigurationService>().LoadAppConfig().ChordNamingStyle,
                arrangement, sp.GetRequiredService<ProjectState>().ActiveProject?.Chart)
        });
        services.AddSingleton<IShapePanelScreen, ShapesPanelViewModel>();
        // The Rocksmith mix's state: the transport's gain stage and the app's stem mixer gate share it.
        services.AddSingleton<RocksmithMixState>();
        // Arrangements ▸ Convert tuning's rows.
        services.AddSingleton<ConvertTuningMenu>();
    }
}
