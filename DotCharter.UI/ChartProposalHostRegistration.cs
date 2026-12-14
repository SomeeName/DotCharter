using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;
using DotCharter.Services.Session;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.UI;

/// <summary>Registers the proposal host so that a reject or a withdraw, which notes the proposal in the project's history, marks the project unsaved.</summary>
internal static class ChartProposalHostRegistration
{
    public static IServiceCollection AddChartProposalHost(this IServiceCollection services) =>
        services.AddSingleton(sp => new ChartProposalHost(
            sp.GetRequiredService<IFingeringGenerationService>(),
            sp.GetRequiredService<ChartQualityReporter>(),
            sp.GetRequiredService<IFretAnchorGenerationService>(),
            sp.GetRequiredService<IAppLogger>(),
            DotCharter.Mcp.McpFindingText.English)
        {
            ProjectChanged = () => sp.GetRequiredService<IProjectSessionService>().MarkProjectDirty(),
            Operations = ChartOperationRegistry.For(sp.GetRequiredService<IChordNamingPolicy>())
        });
}
