namespace DotCharter.Presentation.Screens.Settings;

/// <summary>A tab a curated surface can narrow to some of its rows, on top of the search and the page split.</summary>
public interface ISettingsCuratedTab
{
    /// <summary>Shows only <paramref name="rows" /> (full row keys); null shows every row again.</summary>
    void ShowOnly(IReadOnlySet<string>? rows);
}

/// <summary>One section of a curated settings surface: a Settings page, and the rows of each tab it shows (null: all).</summary>
public sealed record CuratedSettingsSection(string PageKey, IReadOnlyDictionary<string, IReadOnlySet<string>?> Rows)
{
    public SettingsRailEntry Entry => SettingsRail.Entries.Single(e => e.Key == PageKey);
}

/// <summary>
///     The Play Mode settings window: the Settings pages a run needs, each
///     narrowed to the rows that matter mid-song. Every row here is a row of a
///     Settings page, drawn by that page's own view and saved by its own tab.
/// </summary>
public static class PlayModeSettingsSections
{
    public static IReadOnlyList<CuratedSettingsSection> All { get; } =
    [
        new(SettingsPageKeys.Play, new Dictionary<string, IReadOnlySet<string>?> { [SettingsTabKeys.Play] = null }),
        new(SettingsPageKeys.Display, new Dictionary<string, IReadOnlySet<string>?>
        {
            [SettingsTabKeys.Appearance] = Keys("appearance.", "uiScale"),
            [SettingsTabKeys.Graphics] = Keys("graphics.", "renderScale", "maxFps", "cameraDistance", "anchorPreview",
                "anchorSweep", "highwayNearFade", "noteHitExplosions", "enhancedHitFeedback", "hitSparks", "beatPulse",
                "depthFog", "vignette", "highwayLighting", "bloom", "stringShimmer", "filmicTonemap", "showlightBeams",
                "showlightFog", "crowdBackground")
        }),
        new(SettingsPageKeys.Audio, new Dictionary<string, IReadOnlySet<string>?>
        {
            [SettingsTabKeys.Audio] = Keys("audio.", "driver", "device", "enableInput", "inputDriver", "inputDevice",
                "autoFollow", "sampleRate", "bufferSize")
        }),
        new(SettingsPageKeys.Keybinds, new Dictionary<string, IReadOnlySet<string>?>
        {
            [SettingsTabKeys.Keybinds] = Keys("keybinds.", "PlayPause", "ToggleMetronome", "ToggleClaps", "SpeedUp",
                "SpeedDown", "SetLoopStart", "SetLoopEnd", "ToggleLoop", "SeekStart", "SeekEnd")
        })
    ];

    /// <summary>The tab keys the window needs.</summary>
    public static IReadOnlySet<string> Tabs { get; } = All.SelectMany(s => s.Rows.Keys).ToHashSet(StringComparer.Ordinal);

    private static HashSet<string> Keys(string prefix, params string[] rows) =>
        rows.Select(r => prefix + r).ToHashSet(StringComparer.Ordinal);
}
