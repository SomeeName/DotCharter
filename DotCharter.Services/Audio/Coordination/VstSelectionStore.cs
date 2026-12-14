
namespace DotCharter.Services.Audio.Coordination;

/// <summary>
///     The saved VST selections of the editor transport: the guitar FX chain and the
///     instrument plugin, read once at startup and written back on every edit. Also the
///     one place that says which scanned plugins the host offers (VST3 only) and which
///     saved paths it may load.
/// </summary>
public sealed class VstSelectionStore(IConfigurationService configService)
{
    /// <summary>
    ///     Tracks whether the initial VST scan has finished restoring last-used
    ///     selections. Change notifications fire during restore; without this flag
    ///     we'd persist whatever "None" value the ComboBox had before matching up.
    /// </summary>
    public bool RestoreComplete { get; set; }

    /// <summary>
    /// Reads the persisted VST selections from the app config (running the
    /// legacy single-VST3 → chain migration if needed) so the scan worker can
    /// push them to the audio service before the UI-thread restore runs.
    /// Thread-safe: the config service caches in memory and the returned
    /// entries are fresh copies.
    /// </summary>
    public (List<VstChainEntry> Chain, string? InstrumentPath) Load()
    {
        var cfg = configService.LoadAppConfig();

        // Migrate the legacy single-VST3 selection into a one-entry chain so
        // upgrading users keep their effect.
        if (cfg.GuitarVstChain.Count == 0 &&
            !string.IsNullOrEmpty(cfg.LastGuitarVstPath) &&
            cfg.LastGuitarVstPath.EndsWith(".vst3", StringComparison.OrdinalIgnoreCase))
        {
            cfg.GuitarVstChain =
            [
                // Player 0 explicitly: the legacy single-VST3 selection predates
                // per-player chains, so it is the single-player chain by definition.
                new() { Id = Guid.NewGuid(), PluginPath = cfg.LastGuitarVstPath, Bypass = false, Player = 0 }
            ];
            cfg.LastGuitarVstPath = string.Empty;
            configService.SaveAppConfig(cfg);
        }

        var chain = cfg.GuitarVstChain
            // Player travels with the slot on EVERY copy. Dropping it here
            // destroyed a persisted "Player": 1 on the first launch after it was
            // written, and the seat could never come back.
            .Select(e => new VstChainEntry
            { Id = e.Id, PluginPath = e.PluginPath, Bypass = e.Bypass, Player = e.Player })
            .ToList();

        // VST3-only host: restore only valid .vst3 paths (legacy .dll paths
        // are silently dropped). The previous build had this predicate
        // inverted, which meant a freshly-installed user with a saved
        // instrument VST3 never got it auto-loaded at startup — the plugin
        // would only attach after the user opened Settings and re-selected
        // it from the dropdown.
        var instrumentPath =
            !string.IsNullOrEmpty(cfg.LastInstrumentVstPath) &&
            cfg.LastInstrumentVstPath.EndsWith(".vst3", StringComparison.OrdinalIgnoreCase)
                ? cfg.LastInstrumentVstPath
                : null;

        return (chain, instrumentPath);
    }

    /// <summary>Saves the guitar chain; nothing until the startup restore has finished.</summary>
    public void SaveChain(IReadOnlyList<VstChainEntry> chain)
    {
        if (!RestoreComplete) return;
        var cfg = configService.LoadAppConfig();
        cfg.GuitarVstChain = [.. chain];
        configService.SaveAppConfig(cfg);
    }

    /// <summary>Saves the last guitar or instrument plugin path; nothing until the startup restore has finished.</summary>
    public void SaveLastPath(bool guitar, string path)
    {
        if (!RestoreComplete) return;

        var cfg = configService.LoadAppConfig();
        if (guitar) cfg.LastGuitarVstPath = path;
        else cfg.LastInstrumentVstPath = path;
        configService.SaveAppConfig(cfg);
    }

    /// <summary>
    ///     The scanned plugins the pickers offer. VST3-only host. VST2 plugins are not scanned
    ///     or hosted; the chain and instrument dropdowns accept .vst3 only.
    /// </summary>
    public static IEnumerable<VstPluginInfo> Vst3Only(IEnumerable<VstPluginInfo> plugins)
        => plugins.Where(p => !string.IsNullOrEmpty(p.PluginPath) &&
                              string.Equals(Path.GetExtension(p.PluginPath), ".vst3", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    ///     Only a path the scanner reported is handed to the engine. The chain comes out
    ///     of a settings file, and "the path exists" is not a reason to load native code
    ///     from it: a restored backup or a copied config could name a plug-in anywhere.
    /// </summary>
    public static bool IsScannedPlugin(IReadOnlyList<VstPluginInfo> scanned, string? path)
        => !string.IsNullOrWhiteSpace(path) &&
           scanned.Any(p => string.Equals(p.PluginPath, path, StringComparison.OrdinalIgnoreCase));
}
