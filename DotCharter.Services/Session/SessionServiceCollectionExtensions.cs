using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Services.Session;

/// <summary>Registers the session's own collaborators that the composition root resolves.</summary>
public static class SessionServiceCollectionExtensions
{
    /// <summary>The per-project view memory and the app configuration store
    /// <see cref="ProjectSessionService" /> takes by constructor.</summary>
    public static IServiceCollection AddSessionSupport(this IServiceCollection services)
        => services
            .AddSingleton<ProjectViewMemory>()
            .AddSingleton<AppConfigStore>();
}
