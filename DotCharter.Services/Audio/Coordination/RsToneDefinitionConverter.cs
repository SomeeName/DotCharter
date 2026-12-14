using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Dsp.Tones;
using DotCharter.Tone.Parsing.Psarc;

namespace DotCharter.Services.Audio.Coordination;

/// <summary>
///     Tone JSON → <see cref="DcRigPreset" />, keyed the way every lookup in
///     <see cref="RsTonePlaybackCoordinator" /> expects. Shared by the package cache
///     and the editor preview so the two sources cannot drift on key normalization
///     (the one thing that makes a tone silently fail to apply). Not thread-safe:
///     the coordinator calls it under its convert gate.
/// </summary>
internal sealed class RsToneDefinitionConverter(IAppLogger? logger)
{
    private readonly RsToneConverter _converter = new();

    /// <summary>Converts every definition into the three maps, by trimmed key AND
    /// name (the key wins); a definition that fails to parse or convert is logged and
    /// skipped.</summary>
    public void ConvertInto(
        IReadOnlyList<PsarcToneDefinition> defs,
        Dictionary<string, DcRigPreset> presets,
        Dictionary<string, ConversionReport> reports,
        Dictionary<string, float> volumes)
    {
        foreach (var def in defs)
        {
            RsTone tone;
            DcRigPreset preset;
            ConversionReport report;
            try
            {
                tone = RsToneJsonParser.Parse(def);
                // ConvertFilled, not Convert: omitted params must be pinned to
                // catalogue defaults or a mid-song switch inherits the previous
                // tone's values on reused nodes (see RsToneConverter.ConvertFilled).
                preset = _converter.ConvertFilled(tone, out report);
                // The game's own input stage: every tone it plays sits
                // behind a gate that follows the player's noise floor.
                preset = RsInputGate.Prepend(preset);
            }
            catch (Exception ex)
            {
                logger?.Warning(AppLogCategory.Audio, $"RsTone: converting tone '{def.Key}' failed; skipped.", ex);
                continue;
            }

            // Index by both Key and Name (Key wins) so ToneChange.ToneName resolves
            // whichever the chart used. Keys are trimmed (and the dictionary is
            // case-insensitive) so a stray space / case difference between the
            // chart's tone reference and the manifest key still matches.
            var normKey = RsToneArrangementTones.NormalizeKey(def.Key);
            if (normKey.Length > 0)
            {
                presets[normKey] = preset;
                reports[normKey] = report;
                volumes[normKey] = tone.VolumeDb;
            }

            var normName = RsToneArrangementTones.NormalizeKey(def.Name);
            if (normName.Length > 0)
            {
                if (presets.TryAdd(normName, preset)) volumes[normName] = tone.VolumeDb;
                reports.TryAdd(normName, report);
            }
        }
    }
}
