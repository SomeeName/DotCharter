using DotCharter.Presentation.Dialogs;
using DotCharter.Presentation.Navigation;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.UI.ViewModels.Editor;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DotCharter.UI.Views.Shell;

/// <summary>
///     The screen and dialog machinery's registrations, called once from
///     <c>App.ConfigureServices</c>: the <see cref="ScreenCatalog" />, a
///     navigator per <see cref="ScreenHost" /> scope, and the app-wide dialogs.
/// </summary>
public static class ScreenShellModule
{
    public static void Register(IServiceCollection services)
    {
        services.AddSingleton(ScreenCatalog.Default);
        NavigationModule.Register(services);
        DialogsModule.Register(services);
        // The 2D view's pointer time and width are the chart editor's; Paste Special reads the same object.
        services.Replace(ServiceDescriptor.Singleton(sp => sp.GetRequiredService<ChartEditorViewModel>().TimelineView));
        // A held proposal's Add silence says its result on the status bar (last registration wins).
        services.AddSingleton<IProjectSilencePadding>(sp => new StatusLineSilencePadding(
            (IProjectSilencePadding)sp.GetRequiredService<ITempoMapMaintenance>(), sp.GetRequiredService<ProjectState>(),
            sp.GetRequiredService<ILocalizationService>()));
    }
}
