using DotCharter.Core.Domain.Project;
using DotCharter.Services.Export;
using DotCharter.Services.Export.Rocksmith;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>The paths the Rocksmith export dialog opens with: the remembered ones, else the defaults.</summary>
internal static class RocksmithExportPrefillPaths
{
    /// <summary>A remembered name derived from the title and artist of that day follows today's; a typed one stays.</summary>
    public static string Output(ExportDraft? draft, string derivedPackageName, AppConfig config, string projectPath, ChartProject project,
        IExportTargetWriter files) =>
        !string.IsNullOrWhiteSpace(draft?.OutputPath)
            ? RocksmithReleaseName.Retarget(draft.OutputPath, draft.DerivedPackageName, derivedPackageName) ?? draft.OutputPath
            : !string.IsNullOrWhiteSpace(project.Chart.ExportOutputPath)
                ? project.Chart.ExportOutputPath
                : Path.Combine(ExportPathDefaults.ExportDirectory(config, projectPath, files), ExportPathDefaults.PackageFileName(project));

    public static string Audio(ExportDraft? draft, ChartProject project, string audioFileName, string projectPath, IExportTargetWriter files) =>
        !string.IsNullOrWhiteSpace(draft?.AudioPath) ? draft.AudioPath
            : ExportPathDefaults.ProjectAudio(project, audioFileName, projectPath, files) ?? "";

    /// <summary>The cover art already set stays; otherwise the project's own.</summary>
    public static string Cover(string current, ChartProject project, string projectPath, IExportTargetWriter files) =>
        string.IsNullOrWhiteSpace(current) ? ExportPathDefaults.CoverArt(project, projectPath, files) : current;
}
