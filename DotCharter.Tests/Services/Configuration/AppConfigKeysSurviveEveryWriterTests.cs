using System.Text.Json;
using DotCharter.Services.Infrastructure.Backup;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Services.Configuration;

/// <summary>
///     The keys in <c>appconfig.json</c> were saved away empty. The product never
///     edits them, so no writer may change them: each test loads a config holding
///     (synthetic) keys, saves it through one writer, and reads the file back. The
///     first test is the path that emptied them: a service that loaded its config from
///     one folder later saved it into another.
/// </summary>
[Collection("CwdSerialized")]
public sealed class AppConfigKeysSurviveEveryWriterTests : IDisposable
{
    private static readonly string TocHex = Convert.ToHexString(TestRocksmithKeys.SyntheticToc);
    private static readonly string PcHex = Convert.ToHexString(TestRocksmithKeys.SyntheticSngPc);
    private static readonly string MacHex = Convert.ToHexString(TestRocksmithKeys.SyntheticSngMac);

    private static readonly string WithKeys =
        $$"""{ "LanguageCulture": "de-DE", "RocksmithKeys": { "PsarcToc": "{{TocHex}}", "SngPc": "{{PcHex}}", "SngMac": "{{MacHex}}" } }""";

    private readonly string _originalCwd;
    private readonly string _tempDir;
    private readonly string _otherDir;
    private readonly List<JsonConfigurationService> _services = [];

    public AppConfigKeysSurviveEveryWriterTests()
    {
        _originalCwd = Directory.GetCurrentDirectory();
        _tempDir = Path.Combine(Path.GetTempPath(), "DotCharterTests_" + Guid.NewGuid().ToString("N"));
        _otherDir = Path.Combine(Path.GetTempPath(), "DotCharterTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        Directory.CreateDirectory(_otherDir);
        Directory.SetCurrentDirectory(_tempDir);
        WritablePaths.OverrideRootsForTesting(_tempDir, _tempDir);
    }

    public void Dispose()
    {
        foreach (var service in _services) service.Dispose();
        WritablePaths.OverrideRootsForTesting(null, null);
        Directory.SetCurrentDirectory(_originalCwd);
        BestEffortDelete.Directory(_tempDir);
        BestEffortDelete.Directory(_otherDir);
    }

    private string ConfigPath => Path.Combine(_tempDir, "appconfig.json");

    private JsonConfigurationService NewService()
    {
        var service = new JsonConfigurationService(TimeSpan.Zero, null);
        _services.Add(service);
        return service;
    }

    private static JsonElement KeysIn(string path)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        return json.RootElement.GetProperty("RocksmithKeys").Clone();
    }

    private static void AssertKeys(string path)
    {
        var keys = KeysIn(path);
        Assert.Equal(TocHex, keys.GetProperty("PsarcToc").GetString());
        Assert.Equal(PcHex, keys.GetProperty("SngPc").GetString());
        Assert.Equal(MacHex, keys.GetProperty("SngMac").GetString());
    }

    [Fact]
    public void A_service_saves_into_the_file_it_loaded_from_even_when_the_root_moved_since()
    {
        // The service loads a fresh config (no file, no keys) from one folder ...
        var service = NewService();
        service.LoadAppConfig();

        // ... the config root then points somewhere else, where a config with keys lives ...
        File.WriteAllText(Path.Combine(_otherDir, "appconfig.json"), WithKeys);
        WritablePaths.OverrideRootsForTesting(_otherDir, _otherDir);

        // ... and the next save must not land on that file.
        service.Update(c => c.LanguageCulture = "ja-JP");
        service.Flush();

        AssertKeys(Path.Combine(_otherDir, "appconfig.json"));
        Assert.Equal("ja-JP", JsonDocument.Parse(File.ReadAllText(ConfigPath)).RootElement.GetProperty("LanguageCulture").GetString());
    }

    [Fact]
    public void Save_of_the_loaded_config_keeps_the_keys()
    {
        File.WriteAllText(ConfigPath, WithKeys);
        var service = NewService();
        service.SaveAppConfig(service.LoadAppConfig());
        service.Flush();
        AssertKeys(ConfigPath);
    }

    [Fact]
    public void Update_and_UpdateAndWrite_keep_the_keys()
    {
        File.WriteAllText(ConfigPath, WithKeys);
        var service = NewService();
        service.Update(c => c.LanguageCulture = "ja-JP");
        Assert.True(service.UpdateAndWrite(c => c.LanguageCulture = "en-US"));
        AssertKeys(ConfigPath);
    }

    [Fact]
    public void A_save_from_a_default_config_keeps_the_keys_on_disk()
    {
        File.WriteAllText(ConfigPath, WithKeys);
        var service = NewService();
        service.LoadAppConfig();
        service.SaveAppConfig(new AppConfig());
        service.Flush();

        AssertKeys(ConfigPath);
        Assert.NotNull(RocksmithKeysConfig.TryParseKey(service.LoadAppConfig().RocksmithKeys.PsarcToc, out _));
    }

    [Fact]
    public void Keys_pasted_into_the_file_while_the_app_runs_survive_its_next_save()
    {
        var service = NewService();
        service.LoadAppConfig();
        File.WriteAllText(ConfigPath, WithKeys);

        service.Update(c => c.LanguageCulture = "ja-JP");
        service.Flush();

        AssertKeys(ConfigPath);
    }

    [Fact]
    public void A_reload_after_an_outside_replace_keeps_the_keys()
    {
        var service = NewService();
        service.LoadAppConfig();
        File.WriteAllText(ConfigPath, WithKeys);
        service.InvalidateCache();

        service.Update(c => c.LanguageCulture = "ja-JP");
        service.Flush();

        AssertKeys(ConfigPath);
    }

    [Fact]
    public void The_old_key_file_migration_keeps_keys_already_in_the_config()
    {
        File.WriteAllText(ConfigPath, WithKeys);
        File.WriteAllText(Path.Combine(_tempDir, LegacyRocksmithKeyFile.FileName),
            TestRocksmithKeys.LegacyKeyFileText(Pattern(0x44), Pattern(0x55), Pattern(0x66)));

        NewService().LoadAppConfig();

        AssertKeys(ConfigPath);
    }

    [Fact]
    public void A_backup_restore_with_empty_keys_keeps_this_machines_keys()
    {
        const string backup = """{ "LanguageCulture": "ja-JP", "RocksmithKeys": { "PsarcToc": "", "SngPc": "", "SngMac": "" } }""";

        var filtered = AppConfigBackupFilter.TryFilter(backup, WithKeys, _ => false, _ => false)!;
        File.WriteAllText(ConfigPath, filtered.Json);

        AssertKeys(ConfigPath);
        Assert.Equal("ja-JP", JsonDocument.Parse(filtered.Json).RootElement.GetProperty("LanguageCulture").GetString());
    }

    [Fact]
    public void A_backup_restore_that_carries_keys_still_brings_them()
    {
        var backup = WithKeys;
        const string current = """{ "RocksmithKeys": { "PsarcToc": "", "SngPc": "", "SngMac": "" } }""";

        var filtered = AppConfigBackupFilter.TryFilter(backup, current, _ => false, _ => false)!;
        File.WriteAllText(ConfigPath, filtered.Json);

        AssertKeys(ConfigPath);
    }

    [Fact]
    public void The_service_reports_the_keys_removed_only_while_they_are_gone()
    {
        File.WriteAllText(ConfigPath, WithKeys);
        Assert.False(Loaded(NewService()).RocksmithKeysRemoved);

        File.WriteAllText(ConfigPath, """{ "RocksmithKeys": { "PsarcToc": "", "SngPc": "", "SngMac": "" } }""");
        Assert.True(Loaded(NewService()).RocksmithKeysRemoved);

        File.WriteAllText(ConfigPath, WithKeys);
        Assert.False(Loaded(NewService()).RocksmithKeysRemoved);
    }

    private static JsonConfigurationService Loaded(JsonConfigurationService service)
    {
        service.LoadAppConfig();
        return service;
    }

    private static byte[] Pattern(byte seed) => [.. Enumerable.Range(0, 32).Select(i => (byte)(seed + i * 3))];
}
