using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Parsing.Psarc;

namespace DotCharter.Services.Audio.Coordination;

/// <summary>
///     A package's cached conversions and the prepared song's saved tone edits laid
///     over them.
///     <para>
///         <b>Saved edits REPLACE the conversion, per SONG.</b> A package's
///         conversions are cached per package path, and one package (a
///         shared multi-song archive) can hold hundreds of songs, so the edits
///         cannot be baked into that cache: every prepare lays the prepared song's
///         edits over a copy of it (<see cref="Overlay" />), under the
///         tone's key and every name alias that pointed at the converted preset,
///         with an empty report — the player built it, so nothing is approximated.
///     </para>
///     Writes happen under <see cref="RsTonePlaybackCoordinator" />'s convert gate;
///     the reads (<see cref="ResolvePackageToneKey" />, <see cref="WithSongEdits" />)
///     take one reference each and never see a half-built map.
/// </summary>
internal sealed class RsToneSongEditOverlay(IAppLogger? logger)
{
    private static readonly IReadOnlyDictionary<string, string> NoAliases =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlySet<string> NoKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private Dictionary<string, ConversionReport> _baseReports = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, string> _baseAliases = NoAliases;

    /// <summary>Manifest keys the prepared song plays an edit for.</summary>
    private volatile IReadOnlySet<string> _editedKeys = NoKeys;

    /// <summary>The bare (or levelled) conversions of the cached package, by trimmed
    /// key and name. The levelling pass replaces it with its levelled copy.</summary>
    public Dictionary<string, DcRigPreset> BasePresets { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    ///     The package's own key for a tone the chart names by key OR by name —
    ///     what an edit is saved under, so it is found again whichever the chart
    ///     used. Null when the prepared package has no such tone.
    /// </summary>
    public string? ResolvePackageToneKey(string tone) =>
        _baseAliases.TryGetValue(RsToneArrangementTones.NormalizeKey(tone), out var key) ? key : null;

    /// <summary>Publishes a package's fresh conversions as the cached base, with
    /// every trimmed tone key AND name → its manifest key.</summary>
    public void SetBase(
        Dictionary<string, DcRigPreset> presets,
        Dictionary<string, ConversionReport> reports,
        IReadOnlyList<PsarcToneDefinition> defs)
    {
        var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var def in defs)
        {
            var key = RsToneArrangementTones.NormalizeKey(def.Key);
            if (key.Length == 0) continue;
            aliases.TryAdd(key, key);
            var name = RsToneArrangementTones.NormalizeKey(def.Name);
            if (name.Length > 0) aliases.TryAdd(name, key);
        }

        BasePresets = presets;
        _baseReports = reports;
        _baseAliases = aliases;
    }

    /// <summary>The cached conversions with <paramref name="edits" /> (the saved
    /// edits of <paramref name="songIdentity" />) laid over a COPY.</summary>
    public (Dictionary<string, DcRigPreset> Presets, Dictionary<string, ConversionReport> Reports) Overlay(
        string? songIdentity, IReadOnlyDictionary<string, DcRigPreset> edits)
    {
        var basePresets = BasePresets;
        var presets = new Dictionary<string, DcRigPreset>(basePresets, StringComparer.OrdinalIgnoreCase);
        var reports = new Dictionary<string, ConversionReport>(_baseReports, StringComparer.OrdinalIgnoreCase);
        var edited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (rawKey, rig) in edits)
        {
            var key = RsToneArrangementTones.NormalizeKey(rawKey);
            if (!basePresets.TryGetValue(key, out var converted))
            {
                logger?.Info(AppLogCategory.Audio, $"RsTone: saved edit for unknown tone '{rawKey}' ignored.");
                continue;
            }

            // The key, and every alias that resolved to the SAME conversion — a
            // name another tone already claimed keeps pointing at that tone.
            foreach (var (alias, target) in _baseAliases)
            {
                if (string.Equals(target, key, StringComparison.OrdinalIgnoreCase) &&
                    presets.TryGetValue(alias, out var current) && ReferenceEquals(current, converted))
                {
                    presets[alias] = rig;
                    reports[alias] = new ConversionReport();
                }
            }

            edited.Add(key);
        }

        if (edited.Count > 0)
        {
            logger?.Info(AppLogCategory.Audio,
                $"RsTone: {edited.Count} tone(s) of '{songIdentity}' play the player's edit.");
        }

        _editedKeys = edited;
        return (presets, reports);
    }

    /// <summary>The song half of a prepare's summary: which chips play an edit,
    /// and whether an edit may be saved at all (it needs a song to key it by).</summary>
    public RsToneConversionSummary WithSongEdits(RsToneConversionSummary summary, string? songIdentity)
    {
        var edited = _editedKeys;
        var aliases = _baseAliases;
        return summary with
        {
            EditedToneNames = summary.ToneNames
                .Where(n => aliases.TryGetValue(RsToneArrangementTones.NormalizeKey(n), out var key) && edited.Contains(key))
                .ToList(),
            CanSaveToneEdits = summary.HasTones && !string.IsNullOrWhiteSpace(songIdentity)
        };
    }
}
