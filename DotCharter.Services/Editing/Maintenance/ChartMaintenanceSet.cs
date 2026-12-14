// ChartMaintenanceSet: the six maintenance services as one constructor argument for the one view model that uses them all.
namespace DotCharter.Services.Editing.Maintenance;

/// <summary>The six chart maintenance services, held side by side. Callers use the property they need; nothing forwards.</summary>
public sealed record ChartMaintenanceSet(
    ITempoMapMaintenance Tempo,
    IChartGenerationMaintenance Generation,
    IPowerToolMaintenance PowerTools,
    IExportFixMaintenance ExportFixes,
    IChordEditingMaintenance Chords,
    IStructureMaintenance Structure);
