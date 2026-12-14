using System.Globalization;

namespace DotCharter.Services.Parsing.Rscp;

/// <summary>
///     The project file's spelling of a slide-in mark (<see cref="IGuitarSound.SlideIn" />): an optional
///     <c>slideIn="below"</c> or <c>slideIn="above"</c> on a note or chord note. A file without it (every file written
///     before the mark existed) loads unmarked, and an unmarked chart writes no attribute. A start fret the charter set
///     (<see cref="IGuitarSound.SlideInFret" />) is an optional <c>slideInFret</c> beside it.
/// </summary>
internal static class RscpSlideIn
{
    public const string Attribute = "slideIn";

    public const string FretAttribute = "slideInFret";

    public static int? ParseFret(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fret) && fret >= 0 ? fret : null;

    /// <summary>The start fret to write: only on a marked sound, so a stray value never outlives its mark.</summary>
    public static string? FormatFret(IGuitarSound sound) =>
        sound.SlideIn != SlideInDirection.None && sound.SlideInFret is { } fret
            ? fret.ToString(CultureInfo.InvariantCulture)
            : null;

    public static SlideInDirection Parse(string? value) => value switch
    {
        "below" => SlideInDirection.FromBelow,
        "above" => SlideInDirection.FromAbove,
        _ => SlideInDirection.None
    };

    public static string? Format(SlideInDirection direction) => direction switch
    {
        SlideInDirection.FromBelow => "below",
        SlideInDirection.FromAbove => "above",
        _ => null
    };
}
