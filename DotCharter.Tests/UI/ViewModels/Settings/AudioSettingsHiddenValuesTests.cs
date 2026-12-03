using DotCharter.Presentation.Screens.Settings;
using DotCharter.Tone.Audio.Engine;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Tests.UI.ViewModels.Settings;

/// <summary>
///     The Audio values that only the config file could change before #1096: the
///     master limiter, restore tone on startup and the take recorder's two caps.
///     Each one loads into its row, saves back, and the limiter reaches the
///     running engine on Save without a device restart.
/// </summary>
public sealed class AudioSettingsHiddenValuesTests
{
    [Fact]
    public void EachValue_LoadsIntoItsRow_AndSavesBack()
    {
        var (vm, config, engine) = NewVm(c =>
        {
            c.EnableMasterLimiter = false;
            c.MasterLimiterCeilingDb = -2.5f;
            c.RestoreToneOnStartup = false;
            c.LivePlayTakeMaxMinutes = 30;
            c.LivePlayTakeCacheMaxMB = 2048;
        });

        vm.Open();
        Assert.False(vm.EnableMasterLimiter);
        Assert.Equal(-2.5, vm.MasterLimiterCeilingDb, 3);
        Assert.False(vm.RestoreToneOnStartup);
        Assert.Equal(30, vm.TakeMaxMinutes);
        Assert.Equal(2048, vm.TakeCacheMaxMB);

        vm.EnableMasterLimiter = true;
        vm.MasterLimiterCeilingDb = -1.0;
        vm.RestoreToneOnStartup = true;
        vm.TakeMaxMinutes = 5;
        vm.TakeCacheMaxMB = 256;
        Assert.Equal(5, vm.UnsavedSettings.Count);
        vm.SaveCommand.Execute(null);

        var after = config.AppConfig;
        Assert.True(after.EnableMasterLimiter);
        Assert.Equal(-1.0f, after.MasterLimiterCeilingDb);
        Assert.True(after.RestoreToneOnStartup);
        Assert.Equal(5, after.LivePlayTakeMaxMinutes);
        Assert.Equal(256, after.LivePlayTakeCacheMaxMB);
        Assert.Empty(vm.UnsavedSettings);

        // The limiter goes straight to the engine; none of these values moves a device.
        Assert.Equal([MasterLimiterSetting.Create(true, -1.0f)], engine.LimiterPushes);
        Assert.Empty(engine.AppliedConfigs);
    }

    [Fact]
    public void ASave_ThatLeavesTheLimiterAlone_DoesNotPushIt()
    {
        var (vm, _, engine) = NewVm(c => c.MasterLimiterCeilingDb = -0.3f);
        vm.Open();
        vm.TakeMaxMinutes = 20;

        vm.SaveCommand.Execute(null);

        Assert.Empty(engine.LimiterPushes);
    }

    [Fact]
    public void OutOfRangeValues_AreClampedOnSave()
    {
        var (vm, config, engine) = NewVm();
        vm.Open();
        vm.MasterLimiterCeilingDb = -40;
        vm.TakeMaxMinutes = 0;
        vm.TakeCacheMaxMB = 1;

        vm.SaveCommand.Execute(null);

        Assert.Equal(MasterLimiterSetting.MinCeilingDb, config.AppConfig.MasterLimiterCeilingDb);
        Assert.Equal(AudioSettingsRules.MinTakeMinutes, config.AppConfig.LivePlayTakeMaxMinutes);
        Assert.Equal(AudioSettingsRules.MinTakeCacheMB, config.AppConfig.LivePlayTakeCacheMaxMB);
        Assert.Equal(MasterLimiterSetting.MinCeilingDb, engine.LimiterPushes.Single().CeilingDb);
    }

    [Fact]
    public void TheNewRows_AreInTheSearchCatalogue_OnTheAudioPage()
    {
        var rows = AudioSettingsCatalog.Groups(FakeLocalization.English()).SelectMany(g => g.Rows).Select(r => r.Key).ToList();

        foreach (var key in new[] { "limiter", "limiterCeiling", "restoreTone", "takeMaxMinutes", "takeCacheSize" })
            Assert.Contains(AudioSettingsCatalog.Prefix + key, rows);
    }

    private static (AudioSettingsViewModel Vm, FakeConfigurationService Config, FakeAudioPlaybackService Engine) NewVm(
        Action<AppConfig>? seed = null)
    {
        var config = new FakeConfigurationService();
        seed?.Invoke(config.AppConfig);
        var engine = new FakeAudioPlaybackService();
        var latency = new DotCharter.Tests.Presentation.Settings.GraphicsStubs.FakeWizard();
        var vm = new AudioSettingsViewModel(
            engine, engine, config, new ProjectState(), new AudioSettingsWindows(latency), new ProbeNeverLands(),
            FakeLocalization.English());
        return (vm, config, engine);
    }

    /// <summary>The device probe never lands, so Save keeps the configured devices and the routing check stays quiet.</summary>
    private sealed class ProbeNeverLands : IUiDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action action) { }
        public void PostNormal(Action action) { }
        public Task InvokeAsync(Action action) => Task.CompletedTask;
        public Task<T> InvokeAsync<T>(Func<T> func) => Task.FromResult(default(T)!);
        public Task<T> InvokeAsync<T>(Func<Task<T>> func) => Task.FromResult(default(T)!);
    }
}
