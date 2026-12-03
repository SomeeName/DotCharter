using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Services.Configuration;

/// <summary>
///     The metronome and clap levels through the REAL
///     <see cref="JsonConfigurationService" />: saved levels come back after a
///     restart, and a config written before the levels existed loads at full level.
/// </summary>
[Collection("CwdSerialized")]
public sealed class AppConfigClickVolumeRoundTripTests : IDisposable
{
    private readonly string _originalCwd;
    private readonly string _tempDir;
    private readonly List<JsonConfigurationService> _services = [];

    public AppConfigClickVolumeRoundTripTests()
    {
        _originalCwd = Directory.GetCurrentDirectory();
        _tempDir = Path.Combine(Path.GetTempPath(), "DotCharterClickCfg_" + Guid.NewGuid().ToString("N"));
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
    public void BothLevels_SurviveSaveAndLoad()
    {
        var writer = NewService();
        writer.Update(c =>
        {
            c.MetronomeVolumePercent = 35;
            c.ClapVolumePercent = 80;
        });
        writer.Flush();

        var reloaded = NewService().LoadAppConfig();

        Assert.Equal(35, reloaded.MetronomeVolumePercent);
        Assert.Equal(80, reloaded.ClapVolumePercent);
    }

    [Fact]
    public void AnOlderConfigWithoutTheLevels_LoadsAtFullLevel()
    {
        File.WriteAllText(Path.Combine(_tempDir, "appconfig.json"), "{}");

        var config = NewService().LoadAppConfig();

        Assert.Equal(100, config.MetronomeVolumePercent);
        Assert.Equal(100, config.ClapVolumePercent);
    }
}
