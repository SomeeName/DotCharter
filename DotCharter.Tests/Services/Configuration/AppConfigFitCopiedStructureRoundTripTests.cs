using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Services.Configuration;

/// <summary>Arrangements ▸ "Fit to each arrangement" is kept between sessions: saved through the real <see cref="JsonConfigurationService" />, it comes back.</summary>
[Collection("CwdSerialized")]
public sealed class AppConfigFitCopiedStructureRoundTripTests : IDisposable
{
    private readonly string _originalCwd = Directory.GetCurrentDirectory();
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "DotCharterFitCfg_" + Guid.NewGuid().ToString("N"));
    private readonly List<JsonConfigurationService> _services = [];

    public AppConfigFitCopiedStructureRoundTripTests()
    {
        Directory.CreateDirectory(_tempDir);
        Directory.SetCurrentDirectory(_tempDir);
        WritablePaths.OverrideRootsForTesting(_tempDir, _tempDir);
    }

    public void Dispose()
    {
        foreach (var service in _services) service.Dispose();
        WritablePaths.OverrideRootsForTesting(null, null);
        Directory.SetCurrentDirectory(_originalCwd);
        BestEffortDelete.Directory(_tempDir);
    }

    private JsonConfigurationService NewService()
    {
        var service = new JsonConfigurationService(TimeSpan.Zero, null);
        _services.Add(service);
        return service;
    }

    [Fact]
    public void TheSetting_IsOffByDefault_AndSurvivesSaveAndLoad()
    {
        Assert.False(NewService().LoadAppConfig().FitCopiedStructure);

        var writer = NewService();
        writer.Update(c => c.FitCopiedStructure = true);
        writer.Flush();

        Assert.True(NewService().LoadAppConfig().FitCopiedStructure);
    }
}
