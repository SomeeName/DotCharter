namespace DotCharter.Services.Audio.Coordination;

/// <summary>
///     The per-song tone choice a run consults before it drives: follow the global
///     toggle, force the song's in-game tones, or play the player's own saved preset
///     ('My tone') once and never switch.
/// </summary>
internal sealed class RsToneSongPreference(
    IConfigurationService config,
    DotCharter.Tone.Audio.Dsp.Presets.IDspTonePresetService? tonePresets,
    IAppLogger? logger)
{
    /// <summary>The per-song tone preference for the song <paramref name="key" /> names, or null
    /// (= follow the global toggle). Unknown modes read as null. Never throws.</summary>
    public SongTonePreference? Resolve(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;

        try
        {
            if (!config.LoadAppConfig().SongTonePreferences.TryGetValue(key!, out var pref)) return null;
            return pref?.Mode is SongTonePreference.InGameMode or SongTonePreference.MyToneMode ? pref : null;
        }
        catch (Exception ex)
        {
            logger?.Warning(AppLogCategory.Audio, "RsTone: reading the per-song tone preference failed.", ex);
            return null;
        }
    }

    /// <summary>Applies the player's saved preset <paramref name="presetId" /> once (same as
    /// picking it in the pedalboard browser); keeps the current rig when it is gone.</summary>
    public void ApplyMyTone(string presetId)
    {
        if (tonePresets is null || string.IsNullOrWhiteSpace(presetId))
        {
            logger?.Info(AppLogCategory.Audio,
                "RsTone: per-song 'My tone' preference set but no preset chosen (or no preset service) — keeping the current rig.");
            return;
        }

        var result = tonePresets.ApplyById(presetId);
        logger?.Info(AppLogCategory.Audio, result is null
            ? $"RsTone: per-song 'My tone' preset '{presetId}' no longer exists — keeping the current rig."
            : $"RsTone: per-song 'My tone' applied preset '{presetId}' (+{result.Value.Added}/-{result.Value.Removed} nodes, {result.Value.ParamsSet} params); in-game tone switching disabled for this song.");
    }
}

