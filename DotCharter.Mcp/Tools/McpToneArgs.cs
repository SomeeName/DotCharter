namespace DotCharter.Mcp.Tools;

/// <summary>A paging cursor; <c>project</c>, another project or song package to read the tones of instead of the open one.</summary>
internal sealed record TonesArgs(string? Cursor = null, string? Project = null);

/// <summary>One project tone, by its key; <c>project</c>, another project or song package to read it from.</summary>
internal sealed record ToneArgs(string Key, string? Project = null);

/// <summary>Searches the tones of the user's other projects: a text in the tone's name, key or song, and its character (clean, chorus, overdrive, lead, bass).</summary>
internal sealed record SearchTonesArgs(string? Query = null, string? Character = null, string? Cursor = null);

/// <summary>A tone of another project or song package, copied as it is: the file (<c>project</c>) and the tone's key there.</summary>
internal sealed record ProposeToneImportArgs(string Project, string Key, bool? DryRun = null);

/// <summary>One project tone to summarise, by its key.</summary>
internal sealed record ToneSummaryArgs(string Key);

/// <summary>The project tones to level against each other; every project tone when <c>keys</c> is left out.</summary>
internal sealed record ToneLevelsArgs(string[]? Keys = null);

/// <summary>The kinds of gear.</summary>
internal enum McpGearType
{
    /// <summary>Goes in the Amp slot.</summary>
    Amp,

    /// <summary>Goes in the Cabinet slot.</summary>
    Cabinet,

    /// <summary>Goes in PrePedal1-4 and PostPedal1-4.</summary>
    Pedal,

    /// <summary>Goes in Rack1-4.</summary>
    Rack
}

/// <summary>Narrows the gear catalogue: a type, gear keys, a text in the name, key or category; and a paging cursor.</summary>
internal sealed record GearCatalogArgs(McpGearType? Type = null, string[]? Keys = null, string? Search = null, string? Cursor = null);

/// <summary>One knob by its catalogue key, in the knob's own unit (a list knob: the index of the setting).</summary>
internal sealed record KnobArg(string Knob, float Value);

/// <summary>
///     One gear slot: <c>gear</c> puts other gear there at its default knobs, <c>knobs</c> sets only the knobs it names,
///     <c>remove</c> empties a pedal or rack slot.
/// </summary>
internal sealed record GearArg(string Slot, string? Gear = null, KnobArg[]? Knobs = null, bool Remove = false);

/// <summary>A whole new tone; knobs it does not name are at the catalogue's default.</summary>
internal sealed record ProposeToneArgs(string Key, string Name, float VolumeDb, string[] Descriptors, GearArg[] Gear, bool? DryRun = null);

/// <summary>Parts of a tone; everything left out stays as it is.</summary>
internal sealed record ProposeToneEditArgs(string Key, long Revision, string? Name = null, float? VolumeDb = null,
    string[]? Descriptors = null, GearArg[]? Gear = null, bool? DryRun = null);

/// <summary>A tone's new key.</summary>
internal sealed record ProposeToneRenameArgs(string Key, long Revision, string NewKey, bool? DryRun = null);

/// <summary>A tone to delete.</summary>
internal sealed record ProposeToneDeleteArgs(string? Key = null, long? Revision = null, bool? RemoveUnused = null, bool? DryRun = null);

/// <summary>An arrangement's default tone and the full list of tones it uses; a part left out stays.</summary>
internal sealed record ProposeArrangementTonesArgs(int Arrangement, string ArrangementName, long Revision, string? Default = null,
    IReadOnlyList<string>? Tones = null, bool? DryRun = null, string? Base = null);

/// <summary>An edit to hear before proposing it: the parts of <c>propose_tone_edit</c> that change the sound.</summary>
internal sealed record ToneClipEditArg(float? VolumeDb = null, GearArg[]? Gear = null);

/// <summary>
///     A tone clip: the tone by <c>key</c> (optional with <c>proposal</c>), what to hear it against (a held
///     <c>propose_tone_edit</c> proposal id, or an inline <c>edit</c>; neither renders the tone alone), and the input
///     (<c>di</c>, a DI recording; none plays the stock riff) from <c>fromMs</c>, <c>seconds</c> long. With
///     <c>fromMeasure</c> / <c>toMeasure</c> (1-based, inclusive) of an arrangement (<c>arrangement</c> and
///     <c>arrangementName</c>, as in the reads; <c>level</c> the shown one when left out) the clip is those bars instead:
///     the DI recording from where the bars start, or with no DI the chart's own notes played by the synth.
/// </summary>
internal sealed record RenderToneClipArgs(string? Key = null, string? Proposal = null, ToneClipEditArg? Edit = null, string? Di = null,
    double? FromMs = null, double? Seconds = null, int? Arrangement = null, string? ArrangementName = null, int? FromMeasure = null,
    int? ToMeasure = null, int? Level = null);

/// <summary>
///     A tone heard in the running game: the tone by <c>key</c>, played as the stock riff (<c>seconds</c> long) or as the
///     chart's notes of <c>fromMeasure</c> to <c>toMeasure</c> of an arrangement (as in <c>render_tone_clip</c>);
///     <c>saveClip</c> writes the game's recording as a WAV file, <c>compareRig</c> also renders the tone through
///     DotCharter's rig and compares the two.
/// </summary>
internal sealed record MeasureGameToneArgs(string Key, double? Seconds = null, int? Arrangement = null, string? ArrangementName = null,
    int? FromMeasure = null, int? ToMeasure = null, int? Level = null, bool SaveClip = false, bool CompareRig = false);
