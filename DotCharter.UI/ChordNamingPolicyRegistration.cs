using DotCharter.Services.Editing.ChordShapes;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.UI;

/// <summary>Registers the chord-naming policy that reads the live config and the open project.</summary>
internal static class ChordNamingPolicyRegistration
{
    public static IServiceCollection AddChordNamingPolicy(this IServiceCollection services) =>
        services.AddSingleton<IChordNamingPolicy>(sp => new ConfigChordNamingPolicy(
            sp.GetRequiredService<IConfigurationService>(), sp.GetService<ProjectState>()));
}
