using DotCharter.Services.Editing.Arrangements;
using DotCharter.Services.Editing.Improvement;
using DotCharter.Services.Editing.Phrases;
using DotCharter.Services.Editing.Refret;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Services.Editing;

/// <summary>Registers the charting power tools.</summary>
public static class ChartingPowerToolsServiceCollectionExtensions
{
    /// <summary>Improvement, level squash and generation (the inverse of the squash, so self-authored charts
    /// do not export as ONE difficulty), phrase propagation (replays one iteration into every repeat), fret
    /// anchors, fingering, the refret engine (a fretting optimizer: same pitches, minimal hand movement) and the
    /// tuning converter built on it.</summary>
    public static IServiceCollection AddChartingPowerTools(this IServiceCollection services)
        => services
            .AddSingleton<IChartImprovementService, ChartImprovementService>()
            .AddSingleton<ILevelSquashService, LevelSquashService>()
            .AddSingleton<ILevelGenerationService, LevelGenerationService>()
            .AddSingleton<IPhraseIterationPropagationService, PhraseIterationPropagationService>()
            .AddSingleton<IFretAnchorGenerationService, FretAnchorGenerationService>()
            .AddSingleton<Fingering.IFingeringGenerationService, Fingering.FingeringGenerationService>()
            .AddSingleton<IRefretService, RefretService>()
            .AddSingleton<ITuningConversionService, TuningConversionService>();
}
