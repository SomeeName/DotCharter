using System.Globalization;
using DotCharter.Localization;

namespace DotCharter.Presentation.Screens.Editor.InspectorV2;

/// <summary>The footer's line for one staged edit ("Fret E: 3 → 5"), with each field's values in its own words.</summary>
public sealed record PendingEditText(
    ILocalizationService Loc,
    SoundSnapshot Sound,
    IReadOnlyList<SoundChoice> Mute,
    IReadOnlyList<SoundChoice> Legato,
    string NameDraft,
    Func<string, int?, string> Dense,
    Func<string, int?, string?> Parts)
{
    /// <summary>A finger as a cell shows it: T for the thumb, 1 to 4, blank for none.</summary>
    public static string Finger(int? finger) => finger switch
    {
        0 => "T",
        >= 1 and <= 4 => finger.Value.ToString(CultureInfo.InvariantCulture),
        _ => ""
    };

    public string Of(PendingEdit e)
    {
        var field = Loc["InspectorV2_Field_" + char.ToUpperInvariant(e.Key.Field[0]) + e.Key.Field[1..]];
        var label = e.Key.StringIndex is { } s ? Sound.Strings[s].Label : "";
        return Loc.Format("InspectorV2_EditItem", field, label, Show(e.Key.Field, e.Base), Show(e.Key.Field, e.Value));
    }

    private string Show(string field, int? v) => field switch
    {
        PendingFields.Fret => v is { } f ? f.ToString(CultureInfo.CurrentCulture) : "×",
        PendingFields.Finger => v is null ? "–" : Finger(v),
        PendingFields.Ghost => v == 1 ? Loc["InspectorV2_Field_Ghost"] : "–",
        PendingFields.Bend => v == 1 ? Loc["InspectorV3_Bend_Curve"] : "–",
        PendingFields.Anchor => v is { } a ? a.ToString(CultureInfo.CurrentCulture) : "–",
        PendingFields.Name => v == 1 ? NameDraft : Sound.Name,
        PendingFields.Arpeggio or PendingFields.DoubleStop => Loc[v == 1 ? "InspectorV2_On" : "InspectorV2_Off"],
        PendingFields.Mute => Mute.FirstOrDefault(c => c.Value == v)?.Caption ?? "–",
        PendingFields.Legato => Legato.FirstOrDefault(c => c.Value == v)?.Caption ?? "–",
        _ => Parts(field, v) ?? Dense(field, v)
    };
}
