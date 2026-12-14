using DotCharter.Core.Domain.Guitar;
using DotCharter.Localization;

namespace DotCharter.Presentation.Screens.Editor.Inspector;

/// <summary>
///     The single-note card's read-only provenance badges (§6.4): data that round-trips in the
///     model but nothing in the app can author, shown so a charter does not destroy it unseen.
/// </summary>
public sealed class NoteReadouts
{
    public static readonly IReadOnlyList<string> PropertyNames =
    [
        nameof(HasProvenanceBadges), nameof(HasImportedVibratoDepth), nameof(VibratoDepthBadge),
        nameof(HasGraceFret), nameof(GraceFretBadge), nameof(HasNotationDuration),
        nameof(NotationDurationBadge), nameof(NoteIgnoreIsDerived)
    ];

    private readonly ILocalizationService _localization;

    public NoteReadouts(ILocalizationService localization) => _localization = localization;

    public GuitarNote? Note { get; set; }

    // RS writes max(v, 80) and the app only zeroes it: any other depth was imported.
    public bool HasImportedVibratoDepth =>
        Note is { VibratoStrength: > 0 } n && n.VibratoStrength != 80;

    public string VibratoDepthBadge => Note == null
        ? string.Empty
        : _localization.Format("Inspector_More_VibratoDepth", Note.VibratoStrength);

    // Fret 0 is a real (open-string) grace hint, not "absent".
    public bool HasGraceFret => Note?.GraceFret != null;

    public string GraceFretBadge => Note?.GraceFret is { } g
        ? _localization.Format("Inspector_More_Grace", g)
        : string.Empty;

    public bool HasNotationDuration => Note?.NotationDuration != null;

    public string NotationDurationBadge => Note?.NotationDuration is { } d
        ? _localization.Format("Inspector_More_NotationDuration",
            $"{d.Numerator}/{d.Denominator}")
        : string.Empty;

    public bool NoteIgnoreIsDerived => Note?.IgnoreDerived == true;

    // ▸ MORE hides for a note with none of the four badges.
    public bool HasProvenanceBadges =>
        HasImportedVibratoDepth || HasGraceFret || HasNotationDuration || NoteIgnoreIsDerived;
}
