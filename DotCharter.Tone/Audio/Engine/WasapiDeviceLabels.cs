using JuceSharp;

namespace DotCharter.Tone.Audio.Engine;

/// <summary>The user-facing device labels: WASAPI devices get a mode suffix when JUCE lists them under more
/// than one WASAPI type, and the label is parsed back into the bare name and type the engine opens.</summary>
internal static class WasapiDeviceLabels
{
    // Suffix used in user-facing WASAPI labels.
    private const string WasapiSharedSuffix = " (Shared)";

    private const string WasapiExclusiveSuffix = " (Exclusive)";

    private const string WasapiLowLatencySuffix = " (Low Latency)";

    // JUCE registers WASAPI as three AudioIODeviceTypes (Shared, Exclusive,
    // Low-Latency); each physical device appears once per type. We surface
    // all three modes to the user with disambiguating suffixes when more
    // than one mode is actually present for a given device. The bare name
    // (no suffix) always denotes Shared so saved configs keep
    // working.
    internal static string[] LabelWasapiModes(IEnumerable<JuceAudioDevice> devices)
    {
        var byName = new Dictionary<string, List<JuceAudioDevice>>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        foreach (var d in devices)
        {
            if (string.IsNullOrEmpty(d.Name)) continue;
            if (!byName.TryGetValue(d.Name, out var list))
            {
                list = [];
                byName[d.Name] = list;
                order.Add(d.Name);
            }
            list.Add(d);
        }

        var result = new List<string>(order.Count * 3);
        foreach (var name in order)
        {
            var group = byName[name];
            var hasShared = group.Any(d => WasapiModeSuffix(d.TypeName) == WasapiSharedSuffix);
            var hasExclusive = group.Any(d => WasapiModeSuffix(d.TypeName) == WasapiExclusiveSuffix);
            var hasLowLatency = group.Any(d => WasapiModeSuffix(d.TypeName) == WasapiLowLatencySuffix);

            var modeCount = (hasShared ? 1 : 0) + (hasExclusive ? 1 : 0) + (hasLowLatency ? 1 : 0);
            if (modeCount <= 1)
            {
                result.Add(name);
                continue;
            }
            if (hasShared) result.Add(name);
            if (hasExclusive) result.Add(name + WasapiExclusiveSuffix);
            if (hasLowLatency) result.Add(name + WasapiLowLatencySuffix);
        }
        return result.ToArray();
    }

    private static string WasapiModeSuffix(string typeName)
    {
        if (string.IsNullOrEmpty(typeName)) return WasapiSharedSuffix;
        if (typeName.IndexOf("Exclusive", StringComparison.OrdinalIgnoreCase) >= 0) return WasapiExclusiveSuffix;
        if (typeName.IndexOf("Low Latency", StringComparison.OrdinalIgnoreCase) >= 0) return WasapiLowLatencySuffix;
        return WasapiSharedSuffix;
    }

    // Inverse of LabelWasapiModes: turn a user-facing label back into the
    // bare device name + the JUCE AudioIODeviceType name that the native
    // engine needs to pick the right WASAPI mode.
    internal static (string DeviceName, string TypeName) ParseWasapiLabel(string label)
    {
        if (string.IsNullOrEmpty(label)) return (string.Empty, string.Empty);
        if (label.EndsWith(WasapiExclusiveSuffix, StringComparison.Ordinal))
            return (label.Substring(0, label.Length - WasapiExclusiveSuffix.Length), "Windows Audio (Exclusive Mode)");
        if (label.EndsWith(WasapiLowLatencySuffix, StringComparison.Ordinal))
            return (label.Substring(0, label.Length - WasapiLowLatencySuffix.Length), "Windows Audio (Low Latency Mode)");
        if (label.EndsWith(WasapiSharedSuffix, StringComparison.Ordinal))
            return (label.Substring(0, label.Length - WasapiSharedSuffix.Length), "Windows Audio");
        return (label, string.Empty);
    }

    // Used for ASIO lists (driver disambiguation isn't a thing there).
    internal static string[] DedupeDeviceNames(IEnumerable<string> names)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var n in names)
        {
            if (string.IsNullOrEmpty(n)) continue;
            if (seen.Add(n)) result.Add(n);
        }
        return result.ToArray();
    }
}
