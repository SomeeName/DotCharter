using System.Text.Json;
using DotCharter.Services.Export;
using DotCharter.Services.Export.DynamicDifficulty;
using DotCharter.Services.Infrastructure.Backup;
using DotCharter.Tests.Services.Export;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Services.Configuration;

/// <summary>#1155: "Generate dynamic difficulty" off in an older config becomes "Hardest level only", once.</summary>
[Collection("CwdSerialized")]
public sealed class ExportXmlHardestLevelConfigTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dotcharter-hardest-config-").FullName;

    public ExportXmlHardestLevelConfigTests() => WritablePaths.OverrideRootsForTesting(_dir, _dir);

    public void Dispose()
    {
        WritablePaths.OverrideRootsForTesting(null, null);
        BestEffortDelete.Directory(_dir);
    }

    [Theory]
    [InlineData("{\"ExportGenerateDynamicDifficulty\":false}", true)]
    [InlineData("{\"ExportGenerateDynamicDifficulty\":true}", false)]
    [InlineData("{}", false)]
    public void An_older_config_is_migrated_once(string json, bool expected)
    {
        var path = Write(json);
        using var service = new JsonConfigurationService(TimeSpan.Zero, null);
        var config = service.LoadAppConfig();
        Assert.Equal(expected, config.ExportXmlHardestLevelOnly);

        // Turning it off afterwards sticks.
        config.ExportXmlHardestLevelOnly = false;
        service.SaveAppConfig(config);
        service.Flush();
        using var saved = JsonDocument.Parse(File.ReadAllBytes(path));
        Assert.False(saved.RootElement.TryGetProperty("ExportGenerateDynamicDifficulty", out _));
        using var again = new JsonConfigurationService(TimeSpan.Zero, null);
        Assert.False(again.LoadAppConfig().ExportXmlHardestLevelOnly);
    }

    [Theory]
    [InlineData("{\"ExportGenerateDynamicDifficulty\":false}")]
    [InlineData("{\"ExportXmlHardestLevelOnly\":true}")]
    public void A_restored_backup_brings_the_choice_back(string backup)
    {
        Write(AppConfigBackupFilter.TryFilter(backup, "{\"ExportXmlHardestLevelOnly\":false}")!.Json);
        using var service = new JsonConfigurationService(TimeSpan.Zero, null);

        Assert.True(service.LoadAppConfig().ExportXmlHardestLevelOnly);
    }

    [Fact]
    public async Task A_package_built_with_a_migrated_config_has_generated_levels()
    {
        using var keys = TestRocksmithKeys.UseNoKeys();
        Write("{\"ExportGenerateDynamicDifficulty\":false,\"ExportDdLevelCountMode\":\"MLModel\"}");
        using var service = new JsonConfigurationService(TimeSpan.Zero, null);
        var steps = DlcBuilderSteps.FromConfig(service.LoadAppConfig());
        Assert.Equal(DdLevelCountMode.MLModel, steps.LevelCountMode);
        var project = HardestLevelExportTests.SingleLevel();
        var audio = Path.Combine(_dir, "audio.wem");
        await File.WriteAllBytesAsync(audio, new byte[4000], TestContext.Current.CancellationToken);

        var result = await new RocksmithPackageBuilder(new FakeAppLogger()).BuildPsarcAsync(project, new RocksmithBuildOptions
        {
            OutputPath = Path.Combine(_dir, "song_p.psarc"), AudioPath = audio, PreviewAudioPath = audio, DlcKey = "HardestOnly",
            SongLengthMs = project.Beats[^1].Time, IncludeVocals = false, PlainPackage = true, DlcBuilderSteps = steps
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(HardestLevelExportTests.MaxPhraseDifficulty(result.PsarcPath) > 0);
    }

    private string Write(string json)
    {
        var path = Path.Combine(_dir, "appconfig.json");
        File.WriteAllText(path, json);
        return path;
    }
}
