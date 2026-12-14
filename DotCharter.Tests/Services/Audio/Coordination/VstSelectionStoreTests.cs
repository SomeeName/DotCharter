using DotCharter.Services.Audio.Coordination;
using DotCharter.Tone.Audio.Vst;

namespace DotCharter.Tests.Services.Audio.Coordination;

/// <summary>The transport's saved VST selections (#1764).</summary>
public sealed class VstSelectionStoreTests
{
    [Fact]
    public void Load_MigratesTheLegacySingleVst3_AndDropsAnInstrumentThatIsNotVst3()
    {
        var config = new FakeConfigurationService();
        config.AppConfig.LastGuitarVstPath = @"C:\vst\Amp.vst3";
        config.AppConfig.LastInstrumentVstPath = @"C:\vst\Old.dll";

        var (chain, instrument) = new VstSelectionStore(config).Load();

        var entry = Assert.Single(chain);
        Assert.Equal(@"C:\vst\Amp.vst3", entry.PluginPath);
        Assert.Equal(0, entry.Player);
        Assert.Equal(string.Empty, config.AppConfig.LastGuitarVstPath);
        Assert.Single(config.AppConfig.GuitarVstChain);
        Assert.Null(instrument);
    }

    [Fact]
    public void Load_KeepsEachSlotsSeat()
    {
        var config = new FakeConfigurationService();
        config.AppConfig.GuitarVstChain = [new() { Id = Guid.NewGuid(), PluginPath = @"C:\a.vst3", Player = 1 }];
        config.AppConfig.LastInstrumentVstPath = @"C:\Synth.vst3";

        var (chain, instrument) = new VstSelectionStore(config).Load();

        Assert.Equal(1, Assert.Single(chain).Player);
        Assert.Equal(@"C:\Synth.vst3", instrument);
    }

    [Fact]
    public void Saves_WaitForTheStartupRestore()
    {
        var config = new FakeConfigurationService();
        var store = new VstSelectionStore(config);
        VstChainEntry[] chain = [new() { Id = Guid.NewGuid(), PluginPath = @"C:\a.vst3" }];

        store.SaveChain(chain);
        store.SaveLastPath(false, @"C:\Synth.vst3");
        Assert.Empty(config.AppConfig.GuitarVstChain);
        Assert.Equal(string.Empty, config.AppConfig.LastInstrumentVstPath);

        store.RestoreComplete = true;
        store.SaveChain(chain);
        store.SaveLastPath(false, @"C:\Synth.vst3");
        Assert.Single(config.AppConfig.GuitarVstChain);
        Assert.Equal(@"C:\Synth.vst3", config.AppConfig.LastInstrumentVstPath);
    }

    [Fact]
    public void OnlyScannedVst3Plugins_AreOffered_OrLoaded()
    {
        VstPluginInfo[] scanned =
        [
            new() { Name = "A", PluginPath = @"C:\A.VST3" },
            new() { Name = "B", PluginPath = @"C:\B.dll" },
            new() { Name = "C", PluginPath = "" }
        ];

        Assert.Equal(["A"], VstSelectionStore.Vst3Only(scanned).Select(p => p.Name));
        Assert.True(VstSelectionStore.IsScannedPlugin(scanned, @"c:\a.vst3"));
        Assert.False(VstSelectionStore.IsScannedPlugin(scanned, @"C:\Elsewhere.vst3"));
        Assert.False(VstSelectionStore.IsScannedPlugin(scanned, " "));
    }
}
