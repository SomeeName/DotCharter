using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Services.Parsing.GuitarPro;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>Reads a score with the active chord naming policy and the configured import settings; <paramref name="parse" /> is a test seam.</summary>
public sealed class GpImporterFactory(
    IChordNamingPolicy policy,
    IConfigurationService config,
    Func<string, List<int>, GpImportSettings, GpImportResult>? parse = null)
{
    public GpImporter Create() => new(policy);

    public Func<string, List<int>, GpImportSettings, GpImportResult> Parse => parse ?? Create().ImportTracksWithMetadata;

    public GpImportSettings Settings() => GpImportSettings.FromConfig(config.LoadAppConfig());
}
