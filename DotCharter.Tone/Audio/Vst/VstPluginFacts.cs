using JuceSharp;

namespace DotCharter.Tone.Audio.Vst;

/// <summary>Stateless helpers for a loaded plugin: opening its editor in front, its latency in
/// milliseconds, and whether a path names an Ample Sound guitar.</summary>
internal static class VstPluginFacts
{
    // Wrap JuceAudioPlugin.ShowEditor with a managed-side foreground bringup
    // (Windows-only). JUCE's toFront() runs on its own message thread,
    // which Windows blocks from stealing foreground; we have to assist
    // it from the host process by snapshotting our windows, then after
    // a small delay forcing any newly-appeared non-Avalonia top-level
    // window to the front.
    internal static void ShowPluginEditorForegrounded(JuceAudioPlugin plugin)
    {
        if (plugin.IsDisposed) return;
        if (OperatingSystem.IsWindows())
        {
            var before = Win32WindowForegrounder.SnapshotProcessTopLevelWindows();
            plugin.ShowEditor();
            Win32WindowForegrounder.BringNewWindowsToFront(before);
        }
        else
        {
            plugin.ShowEditor();
        }
    }

    // Read the loaded VSTi's reported processing latency and convert to
    // milliseconds at the engine's current sample rate. Returns 0.0 when
    // the engine isn't fully up yet or the plugin reports no latency.
    internal static double ComputeInstrumentLatencyMs(JuceAudioEngine engine, JuceAudioPlugin plugin)
    {
        try
        {
            var samples = plugin.LatencySamples;
            if (samples <= 0) return 0.0;
            var sr = engine.SampleRate;
            if (sr <= 0) return 0.0;
            return samples * 1000.0 / sr;
        }
        catch { return 0.0; }
    }

    internal static bool IsAmpleGuitarPath(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (string.IsNullOrEmpty(name)) return false;
        return name.Contains("Ample", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("AGM", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("AGL", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("AGF", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("AGP", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("AGT", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("AGG", StringComparison.OrdinalIgnoreCase);
    }
}
