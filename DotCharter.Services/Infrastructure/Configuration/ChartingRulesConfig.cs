namespace DotCharter.Services.Infrastructure.Configuration;

/// <summary>
///     The charter's own charting rules, the <c>ChartingRules</c> object of <c>appconfig.json</c>. They are the
///     charter's preferences, the same for every project, and never stored in a project file. Each built-in rule
///     is off by default; while it is on, the chart checker reports where the chart breaks it
///     (<c>Editing/Validation/Rules/ChartingRulesRule</c>). <see cref="Notes" /> is plain text for the rules no check
///     covers; the app only stores it, and an AI app reads it with the rest over MCP (<c>get_charting_rules</c>).
///     Edited in Settings ▸ Charting rules.
/// </summary>
public sealed class ChartingRulesConfig
{
    /// <summary>The effect limit's default: the charting conventions' four pedals and racks per tone.</summary>
    public const int DefaultMaxToneEffects = 4;

    /// <summary>The smallest effect limit the setting takes.</summary>
    public const int MinToneEffects = 0;

    /// <summary>The largest effect limit the setting takes: a tone has twelve effect slots.</summary>
    public const int MaxToneEffectSlots = 12;

    /// <summary>Every phrase starts with a section at the same spot (COUNT and END excepted).</summary>
    public bool PhraseHasSection { get; set; }

    /// <summary>A section that plays no note or chord is called <c>noguitar</c>.</summary>
    public bool EmptySectionIsNoguitar { get; set; }

    /// <summary>An FHP shift sits on the note or chord the hand moves for, or on a phrase start.</summary>
    public bool FhpShiftOnNote { get; set; }

    /// <summary>No FHP shift moves the hand by one fret.</summary>
    public bool NoOneFretFhpShift { get; set; }

    /// <summary>A single note outside the key the song seems to be in is reported (D133).</summary>
    public bool NoteOutsideKey { get; set; }

    /// <summary>A bar that differs from its near repeats is reported (D134).</summary>
    public bool NearRepeatBar { get; set; }

    /// <summary>An FHP that moves the hand for one note it already holds is reported (D129).</summary>
    public bool FhpOneNoteMicroshift { get; set; }

    /// <summary>Whether <see cref="MaxToneEffects" /> is checked.</summary>
    public bool LimitToneEffects { get; set; }

    /// <summary>The most pedals and racks one tone may hold while <see cref="LimitToneEffects" /> is on.</summary>
    public int MaxToneEffects { get; set; } = DefaultMaxToneEffects;

    /// <summary>The charter's other rules as plain text, one per line. Not checked; read over MCP.</summary>
    public string Notes { get; set; } = string.Empty;

    /// <summary>The effect limit, clamped to what a tone can hold.</summary>
    public int EffectLimit => Math.Clamp(MaxToneEffects, MinToneEffects, MaxToneEffectSlots);

    /// <summary>A copy, so a settings page can edit without touching the loaded config.</summary>
    public ChartingRulesConfig Clone() => (ChartingRulesConfig)MemberwiseClone();
}
