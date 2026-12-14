namespace DotCharter.Services.Editing.Tracks;

/// <summary>
///     The main timeline's lane toggles (and the stem pitch lane's height) as the app config keeps them: read onto the
///     active track's ribbon when it becomes active, written back whenever the user changes one, so the rows survive
///     arrangement switches and restarts.
/// </summary>
public static class RibbonVisibilityConfig
{
    /// <summary>Sets <paramref name="ribbon" /> from the saved toggles.</summary>
    public static void Load(RibbonVisibility ribbon, AppConfig config)
    {
        ribbon.ShowTones = config.RibbonShowTones;
        ribbon.ShowSections = config.RibbonShowSections;
        ribbon.ShowPhrases = config.RibbonShowPhrases;
        ribbon.ShowLyrics = config.RibbonShowLyrics;
        ribbon.ShowMeasureMetadata = config.RibbonShowMeasureInfo;
        ribbon.ShowLinks = config.RibbonShowLinks;
        ribbon.ShowShowlights = config.RibbonShowShowlights;
        ribbon.ShowTempoLane = config.RibbonShowTempoLane;
        ribbon.ShowStemPitch = config.RibbonShowStemPitch;
        ribbon.StemPitchHeight = config.RibbonStemPitchHeight;
        ribbon.AutoHideEmpty = config.RibbonAutoHideEmpty;
        ribbon.CompactRows = config.RibbonCompactRows;
    }

    /// <summary>Writes <paramref name="ribbon" />'s toggles into <paramref name="config" />.</summary>
    public static void Save(RibbonVisibility ribbon, AppConfig config)
    {
        config.RibbonShowTones = ribbon.ShowTones;
        config.RibbonShowSections = ribbon.ShowSections;
        config.RibbonShowPhrases = ribbon.ShowPhrases;
        config.RibbonShowLyrics = ribbon.ShowLyrics;
        config.RibbonShowMeasureInfo = ribbon.ShowMeasureMetadata;
        config.RibbonShowLinks = ribbon.ShowLinks;
        config.RibbonShowShowlights = ribbon.ShowShowlights;
        config.RibbonShowTempoLane = ribbon.ShowTempoLane;
        config.RibbonShowStemPitch = ribbon.ShowStemPitch;
        config.RibbonStemPitchHeight = ribbon.StemPitchHeight;
        config.RibbonAutoHideEmpty = ribbon.AutoHideEmpty;
        config.RibbonCompactRows = ribbon.CompactRows;
    }
}
