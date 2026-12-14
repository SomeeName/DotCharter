using System.Globalization;
using DotCharter.Localization;

namespace DotCharter.Presentation.Screens.Editor.InspectorV2;

/// <summary>The words of the sound head and of the technique rows' scope line, from the sound and what is staged.</summary>
internal static class SoundHeadText
{
    public static string Title(SoundSnapshot sound, ILocalizationService loc) => sound.Kind switch
    {
        SoundKind.Note => loc["InspectorV2_Kind_Note"],
        SoundKind.Chord => loc[sound.IsHandShape ? "InspectorV3_Kind_HandShape" : "InspectorV2_Kind_Chord"],
        SoundKind.Multi => sound.Selection is { } picked
            ? loc.Plural("InspectorV3_Multi_Notes_One", "InspectorV3_Multi_Notes_Many", picked.Notes)
            : loc.Format("InspectorV2_Kind_Multi", sound.Count),
        _ => loc["InspectorV2_Kind_None"]
    };

    public static string Subtitle(SoundSnapshot sound, ILocalizationService loc, int played) => sound.Kind switch
    {
        SoundKind.Note => sound.Time,
        SoundKind.Chord => loc.Format("InspectorV2_Sub_Strings", played, sound.Time),
        SoundKind.None => loc["InspectorV2_NoneHint"],
        _ => sound.Selection is { } picked ? loc.Plural("InspectorV3_Multi_Chords_One", "InspectorV3_Multi_Chords_Many", picked.Chords) : ""
    };

    /// <summary>Which strings the technique rows edit: every played one, or the one the strings filter picked.</summary>
    public static string TechniqueScope(SoundSnapshot sound, ILocalizationService loc, int focus, bool played)
    {
        if (focus < 0 || sound.Kind != SoundKind.Chord) return loc["InspectorV2_EditingAll"];
        var label = sound.Strings[focus].Label;
        return played
            ? loc.Format("InspectorV2_EditingString", (sound.Strings.Count - focus).ToString(CultureInfo.InvariantCulture) + " (" + label + ")")
            : loc.Format("InspectorV2_StringNotPlayed", label);
    }
}
