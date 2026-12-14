using DotCharter.Tone.Audio.Tonelab;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.UI.Services;

/// <summary>
///     The two Tonelab handles the MCP server asks for on demand: the offline renderer and the game-session control.
///     Each is looked up when a tool runs, and is null when the Tonelab session is not registered.
/// </summary>
internal static class McpTonelabAccess
{
    public static Func<TonelabOfflineRenderer?> Renderer(IServiceProvider sp, IAppLogger? logger) =>
        () => TonelabOfflineRenderer.Over(sp.GetService<ITonelabSession>(), logger);

    public static Func<TonelabGameSessionControl?> GameSession(IServiceProvider sp) =>
        () => TonelabGameSessionControl.Over(sp.GetService<ITonelabSession>());
}
