using DotCharter.Services.Editing.Arrangements;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Services.Editing.Maintenance;

/// <summary>Registers the chart maintenance services, one per feature.</summary>
public static class ChartMaintenanceServiceCollectionExtensions
{
    /// <summary>The six feature services as singletons and the <see cref="ChartMaintenanceSet" /> holding all six for
    /// the main window. The proposals' <see cref="IProjectSilencePadding" /> (the tempo map's Add silence, with its
    /// result on the status bar) is registered by the app. Also Arrangements ▸ Convert tuning's undoable command.</summary>
    public static IServiceCollection AddChartMaintenance(this IServiceCollection services)
        => services
            .AddSingleton<ITempoMapMaintenance, TempoMapMaintenance>()
            .AddSingleton<IChartGenerationMaintenance, ChartGenerationMaintenance>()
            .AddSingleton<IPowerToolMaintenance, PowerToolMaintenance>()
            .AddSingleton<IExportFixMaintenance, ExportFixMaintenance>()
            .AddSingleton<IChordEditingMaintenance, ChordEditingMaintenance>()
            .AddSingleton<IStructureMaintenance, StructureMaintenance>()
            .AddSingleton<ChartMaintenanceSet>()
            .AddSingleton<ArrangementTuningConversionCommand>();
}
