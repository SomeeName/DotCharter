using DotCharter.Services.Editing.Showlights;
using DotCharter.UI.Editing.Showlights;

namespace DotCharter.UI.Input;

/// <summary>
///     The right-click menu of the timeline's SHOWLIGHTS row, as pure data (realized by
///     <c>ChartRenderer.ShowContextMenu</c> like every timeline menu). On a cue: change it to another
///     cue of its lane, open the Showlights editor, delete it. On an empty spot: add a fog, beams or
///     lasers cue there, or open the editor. Cue names are the palette's words in the UI language.
/// </summary>
public static class ShowlightRowMenu
{
    private static readonly ShowlightLane[] Lanes = [ShowlightLane.Fog, ShowlightLane.Beams, ShowlightLane.Lasers];

    /// <summary>The menu for <paramref name="light" />; <paramref name="setType" /> gets the chosen cue type.</summary>
    public static IReadOnlyList<TimelineMenuItem> ForCue(Showlight light, ILocalizationService loc, Action<string> setType,
        Action delete, Action openEditor)
    {
        var current = ShowlightRowLayout.NoteOf(light);
        var options = ShowlightEdits.Options(ShowlightEdits.LaneOf(light))
            .Select(d => new TimelineMenuItem(null, d.Note == current ? null : () => setType(d.Type),
                LiteralHeader: ShowlightRowLabels.CueName(loc, d), IsEnabled: d.Note != current))
            .ToList();
        return
        [
            new("Showlight_Menu_Change", Children: options),
            TimelineMenuItem.Separator,
            new("Showlight_Menu_OpenEditor", openEditor),
            new("Showlight_Menu_Delete", delete)
        ];
    }

    /// <summary>The menu for an empty spot; <paramref name="add" /> gets the chosen cue type.</summary>
    public static IReadOnlyList<TimelineMenuItem> ForEmpty(ILocalizationService loc, Action<string> add, Action openEditor)
    {
        var items = new List<TimelineMenuItem>();
        foreach (var lane in Lanes)
        {
            var options = ShowlightEdits.Options(lane)
                .Select(d => new TimelineMenuItem(null, () => add(d.Type), LiteralHeader: ShowlightRowLabels.CueName(loc, d)))
                .ToList();
            items.Add(new TimelineMenuItem(AddKey(lane), Children: options));
        }

        items.Add(TimelineMenuItem.Separator);
        items.Add(new TimelineMenuItem("Showlight_Menu_OpenEditor", openEditor));
        return items;
    }

    /// <summary>The "Add fog" / "Add beams" / "Add lasers" key.</summary>
    public static string AddKey(ShowlightLane lane) => lane switch
    {
        ShowlightLane.Fog => "Showlight_Menu_AddFog",
        ShowlightLane.Beams => "Showlight_Menu_AddBeams",
        _ => "Showlight_Menu_AddLasers"
    };
}
