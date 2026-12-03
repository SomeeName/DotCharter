using DotCharter.Presentation.Contracts.Settings;
using DotCharter.Presentation.Screens.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.UI.ViewModels.PlayMode;

/// <summary>
///     The Settings tabs Play Mode's settings window draws, from one scope of its
///     own: the window outlives any Settings page, so it cannot borrow theirs.
///     The audio tab is the app-wide singleton either way.
/// </summary>
public sealed class PlayModeSettingsTabs(IServiceScopeFactory scopes) : IDisposable
{
    private readonly IServiceScope _scope = scopes.CreateScope();

    public IReadOnlyList<ISettingsTab> Tabs =>
    [
        (ISettingsTab)_scope.ServiceProvider.GetRequiredService<IPlaySettingsScreen>(),
        (ISettingsTab)_scope.ServiceProvider.GetRequiredService<IAppearanceSettingsScreen>(),
        (ISettingsTab)_scope.ServiceProvider.GetRequiredService<IGraphicsSettingsScreen>(),
        (ISettingsTab)_scope.ServiceProvider.GetRequiredService<IAudioSettingsScreen>(),
        (ISettingsTab)_scope.ServiceProvider.GetRequiredService<IKeybindsSettingsScreen>()
    ];

    public void Dispose() => _scope.Dispose();
}
