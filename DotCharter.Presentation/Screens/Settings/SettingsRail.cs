namespace DotCharter.Presentation.Screens.Settings;

/// <summary>The rail keys. A tab's <see cref="ISettingsTab.Key" /> is one of these, and its rail row is in <see cref="SettingsRail" />.</summary>
public static class SettingsTabKeys
{
    public const string General = "general";
    public const string Editor = "editor";
    public const string Play = "play";
    public const string ChartingRules = "chartingRules";
    public const string Appearance = "appearance";
    public const string Graphics = "graphics";
    public const string Audio = "audio";
    public const string Files = "files";
    public const string Keybinds = "keybinds";
    public const string StemModels = "stemModels";
    public const string LyricModels = "lyricModels";
    public const string Tone3000 = "tone3000";
    public const string Ai = "ai";
    public const string AiApps = "aiApps";
    public const string Updates = "updates";
}

/// <summary>The rail's pages. A page draws one or more tabs, or only some groups of a tab (<see cref="SettingsRail.PageOf(string, int)" />).</summary>
public static class SettingsPageKeys
{
    public const string General = "general";
    public const string Editor = "editor";
    public const string Play = "play";
    public const string ChartingRules = "chartingRules";
    public const string Display = "display";
    public const string Colors = "colors";
    public const string Audio = "audio";
    public const string ImportExport = "importExport";
    public const string Library = "library";
    public const string OnlineAi = "onlineAi";
    public const string Keybinds = "keybinds";
    public const string Advanced = "advanced";
}

public enum SettingsRailSection
{
    Workspace,
    System,
    FilesOnline,
    Controls
}

/// <summary>One rail row: where it sits, what it says (localization keys) and the tabs its page draws, in order.</summary>
public sealed record SettingsRailEntry(
    string Key,
    SettingsRailSection Section,
    string TitleKey,
    string DescriptionKey,
    string IconKey,
    params string[] Tabs);

/// <summary>
///     The rail, declared once: page order, eyebrows, titles, glyphs and the tabs each page draws. A tab is the
///     unit of load, save and search; a page is what the user sees. A split tab (<see cref="MovedGroups" />) is
///     drawn on each of its pages with the other pages' groups hidden.
/// </summary>
public static class SettingsRail
{
    public static IReadOnlyList<SettingsRailEntry> Entries { get; } =
    [
        new(SettingsPageKeys.General, SettingsRailSection.Workspace,
            "Settings_GeneralTab", "Settings_GeneralTab_Desc", "IconCog",
            SettingsTabKeys.General, SettingsTabKeys.Updates),
        new(SettingsPageKeys.Editor, SettingsRailSection.Workspace,
            "Settings_EditorTab", "Settings_EditorTab_Desc", "IconPencil", SettingsTabKeys.Editor),
        new(SettingsPageKeys.ChartingRules, SettingsRailSection.Workspace,
            "Settings_ChartingRulesTab", "Settings_ChartingRulesTab_Desc", "IconCheck",
            SettingsTabKeys.ChartingRules, SettingsTabKeys.Editor),
        new(SettingsPageKeys.Play, SettingsRailSection.Workspace,
            "Settings_PlayTab", "Settings_PlayTab_Desc", "IconPlay", SettingsTabKeys.Play),
        new(SettingsPageKeys.Display, SettingsRailSection.System,
            "Settings_DisplayPage", "Settings_DisplayPage_Desc", "IconMonitor",
            SettingsTabKeys.Appearance, SettingsTabKeys.Graphics),
        new(SettingsPageKeys.Colors, SettingsRailSection.System,
            "Settings_ColorsPage", "Settings_ColorsPage_Desc", "IconPalette", SettingsTabKeys.Appearance),
        new(SettingsPageKeys.Audio, SettingsRailSection.System,
            "Settings_AudioTab", "Settings_AudioTab_Desc", "IconVolumeHigh", SettingsTabKeys.Audio),
        new(SettingsPageKeys.ImportExport, SettingsRailSection.FilesOnline,
            "Settings_ImportExportPage", "Settings_ImportExportPage_Desc", "IconFolder",
            SettingsTabKeys.Files, SettingsTabKeys.General),
        new(SettingsPageKeys.Library, SettingsRailSection.FilesOnline,
            "Settings_LibraryPage", "Settings_LibraryPage_Desc", "IconUpdate", SettingsTabKeys.Files),
        new(SettingsPageKeys.OnlineAi, SettingsRailSection.FilesOnline,
            "Settings_OnlineAiPage", "Settings_OnlineAiPage_Desc", "IconSparkles",
            SettingsTabKeys.Ai, SettingsTabKeys.AiApps, SettingsTabKeys.Tone3000),
        new(SettingsPageKeys.Keybinds, SettingsRailSection.Controls,
            "Settings_KeybindsTab", "Settings_KeybindsTab_Desc", "IconKeyboard", SettingsTabKeys.Keybinds),
        new(SettingsPageKeys.Advanced, SettingsRailSection.Controls,
            "Settings_AdvancedPage", "Settings_AdvancedPage_Desc", "IconAmp",
            SettingsTabKeys.General, SettingsTabKeys.Audio)
    ];

    /// <summary>
    ///     The groups that sit on another page than their tab's home page (the
    ///     first page listing the tab), keyed by tab and group index. Every
    ///     other group sits on its tab's home page.
    /// </summary>
    public static IReadOnlyDictionary<(string Tab, int Group), string> MovedGroups { get; } =
        new Dictionary<(string Tab, int Group), string>
        {
            // General: logging is Advanced, the Rocksmith export defaults are Import & Export.
            [(SettingsTabKeys.General, 2)] = SettingsPageKeys.Advanced,
            [(SettingsTabKeys.General, 3)] = SettingsPageKeys.ImportExport,
            // Editor: the charting conventions (hand shapes, chord names, note spacing, lyrics) are Charting rules.
            [(SettingsTabKeys.Editor, EditorSettingsViewModel.FirstChartingRulesGroup)] = SettingsPageKeys.ChartingRules,
            [(SettingsTabKeys.Editor, EditorSettingsViewModel.FirstChartingRulesGroup + 1)] = SettingsPageKeys.ChartingRules,
            [(SettingsTabKeys.Editor, EditorSettingsViewModel.FirstChartingRulesGroup + 2)] = SettingsPageKeys.ChartingRules,
            [(SettingsTabKeys.Editor, EditorSettingsViewModel.FirstChartingRulesGroup + 3)] = SettingsPageKeys.ChartingRules,
            // Appearance: the string palette and the theme colours are Colours; scale and the home hero stay on Display.
            [(SettingsTabKeys.Appearance, 1)] = SettingsPageKeys.Colors,
            // Files: backups and the decoded-audio cache are Library & Backups.
            [(SettingsTabKeys.Files, 3)] = SettingsPageKeys.Library,
            [(SettingsTabKeys.Files, 4)] = SettingsPageKeys.Library,
            // Files: the media tools (yt-dlp) are an import concern.
            [(SettingsTabKeys.Files, FilesSettingsViewModel.MediaToolsGroup)] = SettingsPageKeys.ImportExport,
            // Audio: process priority and out-of-process plug-ins are Advanced.
            [(SettingsTabKeys.Audio, AudioSettingsCatalog.ProcessGroup)] = SettingsPageKeys.Advanced
        };

    public static string SectionTitleKey(SettingsRailSection section) => section switch
    {
        SettingsRailSection.Workspace => "Settings_Section_Workspace",
        SettingsRailSection.System => "Settings_Section_System",
        SettingsRailSection.FilesOnline => "Settings_Section_FilesOnline",
        _ => "Settings_Section_Controls"
    };

    /// <summary>
    ///     Tabs drawn as a section of another tab's page, keyed by the hosted tab:
    ///     no rail row of their own, but still loaded, saved, reverted and counted
    ///     on their own. Their view sits in the host's view, and a search hit on
    ///     one of their rows lands on the host's page.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Hosted { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [SettingsTabKeys.StemModels] = SettingsTabKeys.Ai,
        [SettingsTabKeys.LyricModels] = SettingsTabKeys.Ai
    };

    public static SettingsRailEntry? Find(string pageKey) =>
        Entries.FirstOrDefault(e => string.Equals(e.Key, pageKey, StringComparison.Ordinal));

    /// <summary>The tab that draws a tab's view: the tab itself, or its host.</summary>
    public static string HostOf(string tabKey) => Hosted.GetValueOrDefault(tabKey, tabKey);

    /// <summary>A tab's home page: the first page that draws it (or its host). Null for a tab on no page.</summary>
    public static string? HomePageOf(string tabKey)
    {
        var host = HostOf(tabKey);
        return Entries.FirstOrDefault(e => e.Tabs.Contains(host, StringComparer.Ordinal))?.Key;
    }

    /// <summary>The page one group of a tab sits on. A hosted tab's groups all follow its host's home page.</summary>
    public static string? PageOf(string tabKey, int group) =>
        !Hosted.ContainsKey(tabKey) && MovedGroups.TryGetValue((tabKey, group), out var page)
            ? page
            : HomePageOf(tabKey);

    /// <summary>The page a key opens: a page key is itself, a tab key is the tab's home page.</summary>
    public static string PageOf(string key) => Find(key) is not null ? key : HomePageOf(key) ?? key;

    /// <summary>The tabs in rail order, each hosted tab after its host. Throws for a tab on no page;
    /// that is a missing line, not a hidden tab.</summary>
    public static List<ISettingsTab> Order(IEnumerable<ISettingsTab> tabs)
    {
        var byKey = new Dictionary<string, ISettingsTab>(StringComparer.Ordinal);
        foreach (var tab in tabs)
        {
            if (HomePageOf(tab.Key) is null)
                throw new InvalidOperationException($"Settings tab '{tab.Key}' is on no page in SettingsRail.");
            if (!byKey.TryAdd(tab.Key, tab))
                throw new InvalidOperationException($"Settings tab '{tab.Key}' is registered twice.");
        }

        var drawn = Entries.SelectMany(e => e.Tabs).Distinct(StringComparer.Ordinal);
        return
        [
            .. drawn.SelectMany(k => Hosted.Where(h => h.Value == k).Select(h => h.Key).Prepend(k))
                .Where(byKey.ContainsKey).Select(k => byKey[k])
        ];
    }
}
