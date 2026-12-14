using DotCharter.Tone.Audio.Dsp.RsToneConversion;

namespace DotCharter.Services.Audio.Coordination;

/// <summary>
///     What an arrangement says about its tones, read the one way every tone lookup
///     expects: the timeline the rig is switched along, the keys the arrangement
///     names, and the key spelling those lookups match on. Pure; shared by
///     <see cref="RsTonePlaybackCoordinator" />, its converter and
///     <see cref="RsToneSummaryBuilder" /> so they cannot drift.
/// </summary>
internal static class RsToneArrangementTones
{
    /// <summary>The arrangement's tone timeline resolved to ms on the CURRENT beat
    /// map: base tone (StartingTone / ToneBase / ToneA) plus every ToneChange.</summary>
    public static RsToneSchedule BuildSchedule(Arrangement arr, IList<BeatMarker> beats)
    {
        var baseKey = FirstNonEmpty(arr.StartingTone, arr.ToneBase, arr.ToneA);
        var boundaries = new List<(double, string)>(arr.ToneChanges.Count);
        foreach (var tc in arr.ToneChanges)
            boundaries.Add((tc.GetTimeMs(beats), tc.ToneName));
        return new RsToneSchedule(baseKey, boundaries);
    }

    public static List<string> ReferencedToneKeys(Arrangement arr)
    {
        var keys = new List<string>();
        void Add(string? key)
        {
            if (!string.IsNullOrWhiteSpace(key) && !keys.Contains(key, StringComparer.OrdinalIgnoreCase))
                keys.Add(key!);
        }

        Add(arr.StartingTone);
        Add(arr.ToneBase);
        Add(arr.ToneA);
        Add(arr.ToneB);
        Add(arr.ToneC);
        Add(arr.ToneD);
        foreach (var name in arr.ToneNames) Add(name);
        foreach (var tc in arr.ToneChanges) Add(tc.ToneName);
        return keys;
    }

    private static string FirstNonEmpty(params string[] candidates)
    {
        foreach (var c in candidates)
        {
            if (!string.IsNullOrWhiteSpace(c))
                return c;
        }

        return "";
    }

    // Case-insensitive (dictionary comparer) + whitespace-tolerant tone-key
    // matching: chart tone references and manifest keys occasionally differ by
    // a stray leading/trailing space, which would otherwise silently no-op.
    public static string NormalizeKey(string? key) => key?.Trim() ?? "";

    // Preset keys for diagnostics (the map holds both Key and Name aliases for
    // the same preset — good enough to eyeball an unmatched-name mismatch).
    // Capped: a multi-song package (RS1 compatibility disc) converts hundreds
    // of tones, and listing all of them printed multi-KB log lines per lookup.
    public static string DescribeKeys(Dictionary<string, DcRigPreset> presets)
    {
        const int maxListed = 24;
        var keys = presets.Keys;
        return keys.Count <= maxListed
            ? string.Join(", ", keys)
            : string.Join(", ", keys.Take(maxListed)) + $", … +{keys.Count - maxListed} more";
    }
}
