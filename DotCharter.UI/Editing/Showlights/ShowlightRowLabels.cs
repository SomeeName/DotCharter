using System.Globalization;
using System.Text;
using DotCharter.UI.Controls;

namespace DotCharter.UI.Editing.Showlights;

/// <summary>
///     The words a block on the SHOWLIGHTS row prints, per showlight note, in the UI language: the
///     long form names the lane ("Fog: Green"), the short form only the cue ("Green", "Blue+", "On").
///     Colour words are the palette's own (<see cref="ShowlightChipLabelSource.ColourKeys" />), so the
///     row, the Showlights dialog and the 3D preview's chip say the same thing.
/// </summary>
public sealed class ShowlightRowLabels
{
    private readonly Dictionary<int, string> _full = [];
    private readonly Dictionary<int, string> _short = [];

    private ShowlightRowLabels(string fogWord) => FogWord = fogWord;

    /// <summary>The fog lane's name these labels were built with: a different one means the UI language changed.</summary>
    public string FogWord { get; }

    /// <summary>True while <paramref name="loc" /> still speaks the language these labels were built in.</summary>
    public bool Matches(ILocalizationService loc) => string.Equals(loc["Dialog_Showlights_Fog"], FogWord, StringComparison.Ordinal);

    /// <summary>Every character any label uses, each once, for the timeline's glyph atlas.</summary>
    public string AllText { get; private set; } = "";

    /// <summary>"Fog: Green" for <paramref name="note" />.</summary>
    public string Full(int note) => _full.TryGetValue(note, out var text) ? text : "";

    /// <summary>"Green" for <paramref name="note" />.</summary>
    public string Short(int note) => _short.TryGetValue(note, out var text) ? text : "";

    /// <summary>The lane name ("Fog") in the UI language.</summary>
    public static string LaneName(ILocalizationService loc, ShowlightLane lane) => lane switch
    {
        ShowlightLane.Fog => loc["Dialog_Showlights_Fog"],
        ShowlightLane.Beams => loc["Dialog_Showlights_Beams"],
        _ => loc["Dialog_Showlights_Lasers"]
    };

    /// <summary>A cue's own name in the UI language: a colour (a plus beam keeps its "+"), or On / Off.</summary>
    public static string CueName(ILocalizationService loc, ShowlightDefinition definition)
    {
        var name = definition.DisplayName;
        if (name == "On") return loc["Dialog_Showlights_On"];
        if (name == "Off") return loc["Dialog_Showlights_Off"];
        var plus = name.EndsWith('+');
        var colour = plus ? name[..^1] : name;
        var text = ShowlightChipLabelSource.ColourKeys.TryGetValue(colour, out var key) ? loc[key] : colour;
        return plus ? text + "+" : text;
    }

    public static ShowlightRowLabels Build(ILocalizationService loc)
    {
        var labels = new ShowlightRowLabels(loc["Dialog_Showlights_Fog"]);
        var all = new StringBuilder();
        foreach (var definition in ShowlightCatalog.AllDefinitions)
        {
            var cue = CueName(loc, definition);
            var full = string.Format(CultureInfo.InvariantCulture, loc["Ribbon_ShowlightChip"], LaneName(loc, definition.Lane), cue);
            labels._short[definition.Note] = cue;
            labels._full[definition.Note] = full;
            all.Append(full);
        }

        labels.AllText = new string([.. all.ToString().Distinct()]);
        return labels;
    }
}
