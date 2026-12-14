namespace DotCharter.Services.Editing.Proposals;

/// <summary>What a proposal changes. Each kind has its own echo check, rule list and writer.</summary>
public enum ChartProposalKind
{
    /// <summary>FHP anchors in a span; they replace the anchors inside it.</summary>
    Anchors = 0,

    /// <summary>Fingers for listed chords; the anchors stay as they are.</summary>
    Fingering = 1,

    /// <summary>A name per listed chord shape.</summary>
    ChordNames = 2,

    /// <summary>Sections and phrases added, renamed, moved or removed on the beat grid.</summary>
    Structure = 3,

    /// <summary>A new project tone.</summary>
    ToneCreate = 4,

    /// <summary>Parts of one project tone; the rest of it stays value for value.</summary>
    ToneEdit = 5,

    /// <summary>A project tone's key, with every place that names it.</summary>
    ToneRename = 6,

    /// <summary>A project tone that nothing uses goes.</summary>
    ToneDelete = 7,

    /// <summary>Which tones an arrangement's base and slots A to D hold.</summary>
    ToneSlots = 8,

    /// <summary>
    ///     Chart steps from the allow-list (<see cref="ChartOperationRegistry" />), run in order as one undo step.
    ///     They name their own arrangements, so the proposal has none; it quotes the project's revision.
    /// </summary>
    Operations = 9
}

/// <summary>The kinds that are about tones, not about a place in the chart.</summary>
public static class ChartProposalKinds
{
    /// <summary>True for every tone kind.</summary>
    public static bool IsTone(this ChartProposalKind kind) => kind is >= ChartProposalKind.ToneCreate and <= ChartProposalKind.ToneSlots;

    /// <summary>True for the tone kinds that change the project's tones rather than one arrangement.</summary>
    public static bool IsProjectTone(this ChartProposalKind kind) => kind.IsTone() && kind != ChartProposalKind.ToneSlots;

    /// <summary>True for the kinds that belong to the whole project, not one arrangement: the project tones and chart steps.</summary>
    public static bool IsProjectWide(this ChartProposalKind kind) => kind.IsProjectTone() || kind == ChartProposalKind.Operations;
}

/// <summary>Where a held proposal stands.</summary>
public enum ChartProposalStatus
{
    /// <summary>Checked and waiting for the charter.</summary>
    Held = 0,

    /// <summary>The charter applied it: one undo step.</summary>
    Applied = 1,

    /// <summary>The charter rejected it.</summary>
    Rejected = 2,

    /// <summary>The chart changed under it since it was checked; it can only be rejected.</summary>
    Stale = 3,

    /// <summary>The client that sent it took it back.</summary>
    Withdrawn = 4
}

/// <summary>A note as the client saw it: its position, string and fret.</summary>
public sealed record ProposalNote(FractionalPosition Position, int StringIndex, int Fret);

/// <summary>
///     A chord as the client saw it (position and one fret per string, −1 for an unused string),
///     with the fingers (one per string, −1 for none) or the name it proposes.
/// </summary>
public sealed record ProposalChord(
    FractionalPosition Position,
    IReadOnlyList<int> Frets,
    IReadOnlyList<int>? Fingers = null,
    string? Name = null);

/// <summary>An FHP anchor: where it starts, its fret and its width.</summary>
public sealed record ProposalAnchor(FractionalPosition Position, int Fret, int Width);

/// <summary>Section or phrase.</summary>
public enum ChartStructureKind
{
    /// <summary>A section marker.</summary>
    Section = 0,

    /// <summary>A phrase marker.</summary>
    Phrase = 1
}

/// <summary>What a structure change does.</summary>
public enum ChartStructureOp
{
    /// <summary>A new marker at <c>To</c>.</summary>
    Add = 0,

    /// <summary>The marker at <c>From</c> gets a new name.</summary>
    Rename = 1,

    /// <summary>The marker at <c>From</c> moves to <c>To</c>, keeping its name.</summary>
    Move = 2,

    /// <summary>The marker at <c>From</c> goes.</summary>
    Remove = 3
}

/// <summary>
///     One structure change. <c>From</c> and <c>OldName</c> quote the marker the client saw;
///     <c>To</c> and <c>Name</c> are what it proposes. <see cref="Anchors" /> is filled by the
///     gate: the FHP anchor an added or moved phrase needs (E06), per level, in the same undo step.
/// </summary>
public sealed record ChartStructureChange(
    ChartStructureOp Op,
    ChartStructureKind Kind,
    FractionalPosition? From,
    string? OldName,
    FractionalPosition? To,
    string? Name)
{
    /// <summary>Where the change lands: the new place, else the old one.</summary>
    public FractionalPosition At => To ?? From ?? FractionalPosition.Zero;

    /// <summary>The marker's name after the change; null for a remove.</summary>
    public string? NameAfter => Op switch
    {
        ChartStructureOp.Add or ChartStructureOp.Rename => Name,
        ChartStructureOp.Move => OldName,
        _ => null
    };

    /// <summary>The anchors this change brings, per level index.</summary>
    public IReadOnlyList<ChartStructureAnchor> Anchors { get; init; } = [];

    /// <summary>
    ///     Not null on a phrase added or moved: a hand shape held across the new phrase start is split there on every
    ///     level, with these settings (<see cref="PhraseStartHandShapeSplits" />).
    /// </summary>
    public AppConfig? SplitHandShapes { get; init; }
}

/// <summary>An anchor a structure change brings on one level.</summary>
public sealed record ChartStructureAnchor(int Level, FractionalPosition Position, int Fret, int Width);

/// <summary>
///     A client's proposal before it is checked. Only the lists of its <see cref="Kind" /> may be set:
///     <list type="bullet">
///         <item><see cref="ChartProposalKind.Anchors" />: <see cref="Start" /> (and <see cref="End" />, open when null),
///         <see cref="Anchors" />, and the echo of every note and chord in the span (<see cref="Notes" />, <see cref="Chords" />).</item>
///         <item><see cref="ChartProposalKind.Fingering" />: <see cref="Chords" /> with fingers.</item>
///         <item><see cref="ChartProposalKind.ChordNames" />: <see cref="Chords" /> with names.</item>
///         <item><see cref="ChartProposalKind.Structure" />: <see cref="Structure" />.</item>
///         <item>The tone kinds: <see cref="Tone" />. All but <see cref="ChartProposalKind.ToneSlots" /> belong to the
///         project: their arrangement is −1 with an empty name, and they quote the tone's revision instead.</item>
///         <item><see cref="ChartProposalKind.Operations" />: <see cref="Operations" />. Arrangement −1 with an empty
///         name; <see cref="Revision" /> is the PROJECT's <c>GetRevision()</c>.</item>
///     </list>
///     <see cref="Revision" /> is the arrangement's <c>GetRevision()</c> the client read.
/// </summary>
public sealed record ChartProposalRequest(
    string Source,
    ChartProposalKind Kind,
    int ArrangementIndex,
    string ArrangementName,
    long Revision)
{
    /// <summary>The difficulty level the sounds are on.</summary>
    public int LevelIndex { get; init; }

    /// <summary>The start of the anchor span.</summary>
    public FractionalPosition? Start { get; init; }

    /// <summary>The end of the anchor span (exclusive); null runs to the end of the chart.</summary>
    public FractionalPosition? End { get; init; }

    /// <summary>The proposed anchors.</summary>
    public IReadOnlyList<ProposalAnchor>? Anchors { get; init; }

    /// <summary>The echoed notes of the anchor span.</summary>
    public IReadOnlyList<ProposalNote>? Notes { get; init; }

    /// <summary>The echoed chords, with fingers or names for those kinds.</summary>
    public IReadOnlyList<ProposalChord>? Chords { get; init; }

    /// <summary>The structure changes.</summary>
    public IReadOnlyList<ChartStructureChange>? Structure { get; init; }

    /// <summary>The tone change.</summary>
    public ToneProposalRequest? Tone { get; init; }

    /// <summary>The chart steps, in the order they run.</summary>
    public IReadOnlyList<ChartOperationStep>? Operations { get; init; }

    /// <summary>
    ///     The id of a held chart proposal of the same source this one builds on (any kind but the project tones). The
    ///     proposal is checked on the chart as it would be after that one (and the ones it builds on) is applied;
    ///     <see cref="Revision" /> still quotes the live project or arrangement. Null checks against the live chart.
    /// </summary>
    public string? BaseId { get; init; }

    /// <summary>
    ///     Only check it: the same checks run and every problem is listed, but nothing is held, no id is given and the
    ///     project's revision does not move.
    /// </summary>
    public bool DryRun { get; init; }

    /// <summary>
    ///     Chart steps only, and only when asked (never the default): when some steps cannot run, hold the others anyway
    ///     and list the left-out ones in <see cref="ChartProposalVerdict.Skipped" />. A proposal whose remaining steps still
    ///     fail a check is refused as usual.
    /// </summary>
    public bool SkipFailingSteps { get; init; }

    /// <summary>
    ///     Chart steps: the length of the song's audio in ms, so the chart checks before and after the steps know where the
    ///     song ends (the closing fog, D12, is judged at the audio's end, not at the last beat). Null when there is none.
    /// </summary>
    public double? AudioLengthMs { get; init; }
}

/// <summary>Why a proposal was refused: a stable code, a plain English reason and, when known, where.</summary>
public sealed record ChartProposalRejection(string Code, string Reason, FractionalPosition? At = null)
{
    /// <summary>The chart finding's code (such as <c>L07</c>) when the row is about a finding the proposal adds; else null.</summary>
    public string? Finding { get; init; }

    /// <summary>The 1-based number of the chart step the row is about, in a chart-steps proposal; else null.</summary>
    public int? Step { get; init; }
}

/// <summary>
///     The stable rejection codes a client can act on. A tone's gear, knob, volume and key faults keep the codes of the
///     app's own tone check, <see cref="Ai.Generate.RsToneFaultCodes" />.
/// </summary>
public static class ChartProposalRejectionCodes
{
    /// <summary>A field of another kind is set, or one the kind needs is missing.</summary>
    public const string Malformed = "malformed";

    /// <summary>The last row of an answer with more problems than it lists (<see cref="ChartProposalVerdict.MaxRejections" />).</summary>
    public const string MoreRejections = "more";

    /// <summary>The arrangement index and name do not match one arrangement.</summary>
    public const string UnknownArrangement = "unknown-arrangement";

    /// <summary>The arrangement changed since the client read it.</summary>
    public const string StaleRevision = "stale-revision";

    /// <summary>The base a proposal builds on is unknown, not held, not the sender's, or cannot be applied in a check.</summary>
    public const string BadBase = "bad-base";

    /// <summary>The client already has the most proposals waiting for review.</summary>
    public const string TooMany = "too-many";

    /// <summary>More changes than one proposal may carry.</summary>
    public const string TooLarge = "too-large";

    /// <summary>The proposal changes nothing.</summary>
    public const string NoChange = "no-change";

    /// <summary>A quoted sound is not in the chart.</summary>
    public const string UnknownSound = "unknown-sound";

    /// <summary>A sound of the span is missing from the echo.</summary>
    public const string SoundMissing = "sound-missing";

    /// <summary>The same sound is quoted twice.</summary>
    public const string Duplicate = "duplicate";

    /// <summary>The quoted frets are not the chart's.</summary>
    public const string FretsChanged = "frets-changed";

    /// <summary>A finger outside −1..4 or on an unused string.</summary>
    public const string FingerInvalid = "finger-invalid";

    /// <summary>A finger on an open string (L06).</summary>
    public const string FingerOnOpenString = "finger-on-open-string";

    /// <summary>No finger on a fretted string (L07).</summary>
    public const string FingerMissing = "finger-missing";

    /// <summary>An anchor outside the span, or not after the one before it.</summary>
    public const string AnchorPlacement = "anchor-placement";

    /// <summary>The first anchor is not at the span's start.</summary>
    public const string AnchorAtStart = "anchor-start";

    /// <summary>An anchor on or below the capo (L02).</summary>
    public const string AnchorBelowCapo = "anchor-below-capo";

    /// <summary>An anchor off the neck.</summary>
    public const string AnchorRange = "anchor-range";

    /// <summary>A fingering whose index finger is off the fixed anchor's fret (E04).</summary>
    public const string AnchorContradicted = "anchor-contradicted";

    /// <summary>A chord name that is too long, padded or has control characters.</summary>
    public const string NameInvalid = "name-invalid";

    /// <summary>The proposal adds a finding of the inspector's rules.</summary>
    public const string Rules = "rules";

    /// <summary>Not a Rocksmith section name.</summary>
    public const string SectionName = "section-name";

    /// <summary>Not a phrase name Rocksmith keeps.</summary>
    public const string PhraseName = "phrase-name";

    /// <summary>A position off the beat grid, or a section off a bar line.</summary>
    public const string OffGrid = "off-grid";

    /// <summary>A quoted marker is not in the chart.</summary>
    public const string UnknownMarker = "unknown-marker";

    /// <summary>Two changes collide.</summary>
    public const string Conflict = "conflict";

    /// <summary>A chart step that is not on the allow-list (<see cref="ChartOperationRegistry" />).</summary>
    public const string UnknownStep = "unknown-step";

    /// <summary>A chart step that cannot run as asked (the same arrangement twice, nothing to copy, ...).</summary>
    public const string StepFailed = "step-failed";

    /// <summary>A link step names a link group (id and letter) the project does not have.</summary>
    public const string UnknownLinkGroup = "unknown-link-group";

    /// <summary>The beat map is locked, so no step may change the grid.</summary>
    public const string BeatMapLocked = "beat-map-locked";

    /// <summary>The step would put a beat before 0:00.</summary>
    public const string BeforeZero = "before-zero";

    /// <summary>The step would leave a beat faster or slower than the tempo limits.</summary>
    public const string TempoRange = "tempo-range";

    /// <summary>An add-silence step's seconds are outside the menu's range (above 0, at most 600 s).</summary>
    public const string SilenceRange = "silence-range";

    /// <summary>The project has no tone with that key.</summary>
    public const string UnknownTone = "unknown-tone";

    /// <summary>Another tone has that key.</summary>
    public const string ToneExists = "tone-exists";

    /// <summary>The tone is used, so it cannot go.</summary>
    public const string ToneInUse = "tone-in-use";

    /// <summary>The tone's stored body cannot be read.</summary>
    public const string ToneUnreadable = "tone-unreadable";

    /// <summary>Not a gear slot of a tone.</summary>
    public const string UnknownSlot = "unknown-slot";

    /// <summary>The gear slot is empty.</summary>
    public const string SlotEmpty = "slot-empty";

    /// <summary>The amp or the cabinet is missing.</summary>
    public const string SlotRequired = "slot-required";

    /// <summary>A tone would hold more pedals and racks than Rocksmith allows (D23).</summary>
    public const string TooManyEffects = "too-many-effects";

    /// <summary>An arrangement's tone changes would need more than the four slots.</summary>
    public const string TooManyTones = "too-many-tones";

    /// <summary>
    ///     Two arrangements a copy-edits step cannot pair: vocals or no level, or no string tuned alike
    ///     (<see cref="CopyEditsCompatibility" />).
    /// </summary>
    public const string ArrangementMismatch = "arrangement-mismatch";

    /// <summary>No tone change of the arrangement sits at that index or position.</summary>
    public const string UnknownToneChange = "unknown-tone-change";

    /// <summary>The tone is a project tone the arrangement does not declare, and the step did not ask to declare it.</summary>
    public const string ToneNotDeclared = "tone-not-declared";

    /// <summary>The position is before the song starts or after it ends.</summary>
    public const string OutsideSong = "outside-song";

    /// <summary>An event step names a code the Event dialog does not offer (<see cref="DotCharter.Core.Catalogs.RsEventCatalog" />).</summary>
    public const string UnknownEvent = "unknown-event";

    /// <summary>A note step names a fret off the neck (0 to the last fret), or a slide to its own fret.</summary>
    public const string FretRange = "fret-range";

    /// <summary>A note step names a string the arrangement does not have.</summary>
    public const string StringRange = "string-range";

    /// <summary>A note step would put a sound where one already is (a note on that string, a chord, or a hand shape).</summary>
    public const string Overlap = "overlap";

    /// <summary>A hand-shape step names a start with no hand shape on it.</summary>
    public const string UnknownHandShape = "unknown-hand-shape";

    /// <summary>A chord-template step names a template id the arrangement has not got.</summary>
    public const string UnknownTemplate = "unknown-template";

    /// <summary>A step names a chord template by frets that more than one template of the arrangement has.</summary>
    public const string TemplateAmbiguous = "template-ambiguous";

    /// <summary>The template's frets are not the chord's (or the other template's): the step would reshape chords.</summary>
    public const string TemplateFrets = "template-frets";

    /// <summary>Same frets, different arpeggio flavour: a merge would change what the chords export as.</summary>
    public const string TemplateArpeggio = "template-arpeggio";

    /// <summary>A merge names one template as both source and target.</summary>
    public const string SameTemplate = "same-template";

    /// <summary>Nothing uses the template, so a merge has nothing to move.</summary>
    public const string TemplateUnused = "template-unused";

    /// <summary>An annotation step names an index the project's annotation list has not got.</summary>
    public const string UnknownAnnotation = "unknown-annotation";

    /// <summary>A bookmark step names a slot outside 0 to 9.</summary>
    public const string BookmarkSlot = "bookmark-slot";

    /// <summary>An ignore step names a finding the quality report does not list there.</summary>
    public const string UnknownFinding = "unknown-finding";

    /// <summary>The finding is an error, and an error is never ignored.</summary>
    public const string NotIgnorable = "not-ignorable";

    /// <summary>The step would delete the project's last arrangement.</summary>
    public const string LastArrangement = "last-arrangement";

    /// <summary>An arrangement setting is outside what the settings dialog allows (capo, cent offset, strings, tuning).</summary>
    public const string SettingRange = "setting-range";

    /// <summary>A chord or hand shape still uses the template, so it cannot be deleted: merge it into another first.</summary>
    public const string TemplateInUse = "template-in-use";

    /// <summary>A split would take every use of the template: it would only rename it.</summary>
    public const string EveryUse = "every-use";

    /// <summary>A ghost grip is pinned by definition: its pin never changes.</summary>
    public const string GhostGrip = "ghost-grip";

    /// <summary>The panel offers nothing for the shape: no suggested name, or no existing shape that contains it.</summary>
    public const string NoSuggestion = "no-suggestion";

    /// <summary>The named name or shape is not one the panel offers for the shape.</summary>
    public const string NotOffered = "not-offered";

    /// <summary>No vocal track has that index and name.</summary>
    public const string UnknownVocalTrack = "unknown-vocal-track";

    /// <summary>No syllable of the vocal track starts at that position.</summary>
    public const string UnknownLyric = "unknown-lyric";

    /// <summary>Align beat grid to notes finds too few note onsets to suggest a move, and the step names no offset.</summary>
    public const string NoEstimate = "no-estimate";

    /// <summary>The beat grid changed since the recording was analysed: read the alignment again.</summary>
    public const string AlignmentStale = "alignment-stale";

    /// <summary>No riff in the riff library has that id, or that name.</summary>
    public const string UnknownRiff = "unknown-riff";

    /// <summary>More than one riff has that name: name the riff by its id.</summary>
    public const string RiffAmbiguous = "riff-ambiguous";

    /// <summary>The riff cannot be pasted into this arrangement (a string it lacks, or play-only content).</summary>
    public const string RiffDoesNotFit = "riff-does-not-fit";

    /// <summary>Play-only content is never stored outside the chart.</summary>
    public const string PlayOnly = "play-only";

    /// <summary>A revert names no applied proposal that can be taken back, or the places it changed were edited since.</summary>
    public const string NotRevertable = "not-revertable";
}
