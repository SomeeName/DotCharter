using System.Text.Json.Serialization;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.State;

namespace DotCharter.Mcp.Tools;

/// <summary>Arguments of a tool that takes none.</summary>
internal sealed record NoArgs;

/// <summary>Picks an arrangement: its index AND its name; a mismatch is rejected.</summary>
internal sealed record ArrangementArgs(int Arrangement, string ArrangementName);

/// <summary>An arrangement and an optional measure range (1-based, inclusive), with a paging cursor.</summary>
internal sealed record BeatsArgs(int Arrangement, string ArrangementName, int? FromMeasure = null, int? ToMeasure = null,
    string? Cursor = null);

/// <summary>
///     An arrangement, a range in measures (1-based, inclusive) or in milliseconds (end exclusive),
///     the level (the one the editor shows when absent) and a paging cursor.
/// </summary>
internal sealed record RangeArgs(
    int Arrangement,
    string ArrangementName,
    int? FromMeasure = null,
    int? ToMeasure = null,
    double? FromMs = null,
    double? ToMs = null,
    int? Level = null,
    string? Cursor = null);

/// <summary>An arrangement and a paging cursor.</summary>
internal sealed record StructureArgs(int Arrangement, string ArrangementName, string? Cursor = null, bool Compact = false);

/// <summary>The <c>get_anchors</c> range (as <see cref="RangeArgs" />), plus <c>compact</c>: position, fret and a width only where it changes.</summary>
internal sealed record AnchorArgs(
    int Arrangement,
    string ArrangementName,
    int? FromMeasure = null,
    int? ToMeasure = null,
    double? FromMs = null,
    double? ToMs = null,
    int? Level = null,
    string? Cursor = null,
    bool Compact = false);

/// <summary>An arrangement, optionally the template ids to show and a range and level (the templates used there), and a paging cursor.</summary>
internal sealed record TemplateArgs(
    int Arrangement,
    string ArrangementName,
    int[]? Ids = null,
    string? Cursor = null,
    int? FromMeasure = null,
    int? ToMeasure = null,
    double? FromMs = null,
    double? ToMs = null,
    int? Level = null);

/// <summary>An arrangement, an optional range and finding codes, and a paging cursor.</summary>
internal sealed record FindingArgs(
    int Arrangement,
    string ArrangementName,
    int? FromMeasure = null,
    int? ToMeasure = null,
    double? FromMs = null,
    double? ToMs = null,
    string[]? Codes = null,
    string? Cursor = null,
    bool? Summary = null);

/// <summary>An arrangement and level to export (the shown level when absent); a sheet's staves (0 notation, 1 tab, 2 both) and paper.</summary>
internal sealed record ExportLevelArgs(int Arrangement, string ArrangementName, int? Level = null, int? Staves = null, bool? Letter = null);

/// <summary>One of this client's proposals.</summary>
internal sealed record WithdrawArgs(string Id);

/// <summary>wait_proposal: one of this client's proposals and how long to wait for the charter's answer (1 to 600 seconds, default 60).</summary>
internal sealed record WaitProposalArgs(string Id, int? TimeoutSeconds = null);

/// <summary>recheck_proposal: one of this client's held or stale chart-steps proposals; dryRun checks the steps that still fit and holds nothing.</summary>
internal sealed record RecheckProposalArgs(string Id, bool? DryRun = null);

/// <summary>One chart step, by the name <c>propose_steps</c> takes (<c>powerChord</c>).</summary>
internal sealed record DescribeOpArgs(string Name);

/// <summary>
///     list_proposals: only the proposals with this <c>status</c> (held, applied, rejected, stale or withdrawn); all when
///     absent. <c>history</c> also lists the finished proposals the project keeps, from earlier runs too.
/// </summary>
internal sealed record ListProposalsArgs(string? Status = null, bool? History = null);

/// <summary>A note as the client read it.</summary>
internal sealed record NoteEcho(string At, int String, int Fret);

/// <summary>A chord as the client read it: one fret per string, −1 for an unused string.</summary>
internal sealed record ChordEcho(string At, int[] Frets);

/// <summary>A chord with the fingers proposed for it (one per string, −1 for none).</summary>
internal sealed record FingeringChord(string At, int[] Frets, int[] Fingers);

/// <summary>A chord with the name proposed for its shape.</summary>
internal sealed record NamedChord(string At, int[] Frets, string Name);

/// <summary>An FHP anchor: where it starts, its fret and its width.</summary>
internal sealed record AnchorArg(string At, int Fret, int Width);

/// <summary>New FHP anchors for <c>[start, end)</c> with the echo of every note and chord there.</summary>
internal sealed record ProposeAnchorsArgs(
    int Arrangement,
    string ArrangementName,
    long Revision,
    string Start,
    AnchorArg[] Anchors,
    NoteEcho[] Notes,
    ChordEcho[] Chords,
    string? End = null,
    int? Level = null,
    bool? DryRun = null,
    string? Base = null);

/// <summary>Fingers for listed chords.</summary>
internal sealed record ProposeFingeringArgs(int Arrangement, string ArrangementName, long Revision, FingeringChord[] Chords,
    int? Level = null, bool? DryRun = null, string? Base = null);

/// <summary>A name for each listed chord's shape.</summary>
internal sealed record ProposeChordNamesArgs(int Arrangement, string ArrangementName, long Revision, NamedChord[] Chords,
    int? Level = null, bool? DryRun = null, string? Base = null);

/// <summary>
///     One structure change: <c>from</c> and <c>oldName</c> quote the marker as read, <c>to</c>
///     and <c>name</c> are the proposal.
/// </summary>
internal sealed record StructureChangeArg(
    ChartStructureOp Op,
    ChartStructureKind Kind,
    string? From = null,
    string? OldName = null,
    string? To = null,
    string? Name = null);

/// <summary>Sections and phrases to add, rename, move or remove; <c>splitHandShapesAtMarkers</c> splits a hand shape held across a new phrase start.</summary>
internal sealed record ProposeStructureArgs(int Arrangement, string ArrangementName, long Revision, StructureChangeArg[] Changes,
    bool? DryRun = null, bool? SplitHandShapesAtMarkers = null, string? Base = null);

/// <summary>The chart steps a proposal may carry; each one's <see cref="McpStepAttribute" /> is its line in <see cref="McpStepCatalog" />: the server's side of <see cref="ChartOperationRegistry" />.</summary>
internal enum OperationStepOp
{
    /// <summary>Copy the sections and phrases of <c>from</c> onto <c>to</c> (<see cref="CopyStructureStep" />).</summary>
    [McpStep(typeof(CopyStructureStep))]
    CopyStructure = 0,

    /// <summary>Move the whole beat grid by <c>offsetMs</c>, or so measure 1 starts at <c>firstMeasureAtMs</c> (<see cref="MoveBeatGridStep" />).</summary>
    [McpStep(typeof(MoveBeatGridStep))]
    MoveGrid = 1,

    /// <summary>Add <c>count</c> measures at the start or the end (<c>atStart</c>, <see cref="AddMeasuresStep" />).</summary>
    [McpStep(typeof(AddMeasuresStep))]
    AddMeasures = 2,

    /// <summary>Set the tempo of measures <c>fromMeasure</c> to <c>toMeasure</c> to <c>bpm</c> (<see cref="SetMeasureTempoStep" />).</summary>
    [McpStep(typeof(SetMeasureTempoStep))]
    SetTempo = 3,

    /// <summary>Pad <c>seconds</c> of silence onto the audio at the start or the end (<c>atStart</c>, <see cref="AddSilenceStep" />).</summary>
    [McpStep(typeof(AddSilenceStep))]
    AddSilence = 4,

    /// <summary>Link <c>runs</c> that play the same as one new group named <c>name</c> (<see cref="CreateLinkStep" />).</summary>
    [McpStep(typeof(CreateLinkStep))]
    CreateLink = 5,

    /// <summary>Link everything that repeats cleanly in <c>arrangements</c> (<see cref="LinkAllStep" />).</summary>
    [McpStep(typeof(LinkAllStep))]
    LinkAll = 6,

    /// <summary>Add <c>runs</c> to the link group <c>group</c> / <c>groupId</c> (<see cref="AddLinkPlacementStep" />).</summary>
    [McpStep(typeof(AddLinkPlacementStep))]
    AddLinkPlacement = 7,

    /// <summary>Take <c>runs</c> out of the link group (<see cref="UnlinkStep" />).</summary>
    [McpStep(typeof(UnlinkStep))]
    Unlink = 8,

    /// <summary>Split the link group into one group per arrangement (<see cref="SplitLinkGroupStep" />).</summary>
    [McpStep(typeof(SplitLinkGroupStep))]
    SplitLinkGroup = 9,

    /// <summary>Rename the link group to <c>name</c> (<see cref="RenameLinkGroupStep" />).</summary>
    [McpStep(typeof(RenameLinkGroupStep))]
    RenameLinkGroup = 10,

    /// <summary>Copy the charting edits of <c>from</c> onto <c>to</c> where they play the same sound (<see cref="CopyEditsStep" />).</summary>
    [McpStep(typeof(CopyEditsStep))]
    CopyEdits = 11,

    /// <summary>Tools ▸ Fix chart over the whole project: <c>groups</c> errors, polish or both (<see cref="FixChartStep" />).</summary>
    [McpStep(typeof(FixChartStep))]
    FixChart = 12,

    /// <summary>An export finding's Fix on <c>arrangement</c>: <c>fix</c> autoFix, fillFhp or generateStructure (<see cref="ExportFixStep" />).</summary>
    [McpStep(typeof(ExportFixStep))]
    ExportFix = 13,

    /// <summary>Generate hand shapes over every chord of <c>arrangement</c> no hand shape covers (<see cref="GenerateHandShapesStep" />).</summary>
    [McpStep(typeof(GenerateHandShapesStep))]
    GenerateHandShapes = 14,

    /// <summary>Generate FHP for <c>arrangement</c>, replacing its anchors (<see cref="GenerateFhpStep" />).</summary>
    [McpStep(typeof(GenerateFhpStep))]
    GenerateFhp = 15,

    /// <summary>Generate <c>count</c> difficulty levels for <c>arrangement</c> from its hardest one (<see cref="GenerateLevelsStep" />).</summary>
    [McpStep(typeof(GenerateLevelsStep))]
    GenerateLevels = 16,

    /// <summary>Single notes in measures <c>fromMeasure</c> to <c>toMeasure</c> become power chords (<c>big</c>, <see cref="PowerChordStep" />).</summary>
    [McpStep(typeof(PowerChordStep))]
    PowerChord = 17,

    /// <summary>Single notes sharing a position in the measures become chords (<see cref="MergeIntoChordsStep" />).</summary>
    [McpStep(typeof(MergeIntoChordsStep))]
    MergeIntoChords = 18,

    /// <summary>Chords in the measures become their single notes (<see cref="SplitChordsStep" />).</summary>
    [McpStep(typeof(SplitChordsStep))]
    SplitChords = 19,

    /// <summary>Muted strums after a chord in the measures become muted copies of it (<see cref="MutedStrumsToChordsStep" />).</summary>
    [McpStep(typeof(MutedStrumsToChordsStep))]
    MutedStrumsToChords = 20,

    /// <summary>Clear the names of two-string shapes in the whole project (<see cref="RemoveDoubleStopNamesStep" />).</summary>
    [McpStep(typeof(RemoveDoubleStopNamesStep))]
    RemoveDoubleStopNames = 21,

    /// <summary>The Issues tab's Fix for the finding <c>code</c> at <c>at</c> (measure.beat) or <c>ms</c> (and <c>level</c>) in <c>arrangement</c> (<see cref="FixFindingStep" />).</summary>
    [McpStep(typeof(FixFindingStep))]
    FixFinding = 22,

    /// <summary>Generate fingerings (chord template panel) for <c>arrangement</c> (<see cref="GenerateFingeringsStep" />).</summary>
    [McpStep(typeof(GenerateFingeringsStep))]
    GenerateFingerings = 23,

    /// <summary>Generate FHP for the notes and chords of measures <c>fromMeasure</c> to <c>toMeasure</c> (<see cref="GenerateFhpRangeStep" />).</summary>
    [McpStep(typeof(GenerateFhpRangeStep))]
    GenerateFhpRange = 24,

    /// <summary>Apply DLC Builder fixes to <c>arrangement</c> (<see cref="DlcBuilderFixesStep" />).</summary>
    [McpStep(typeof(DlcBuilderFixesStep))]
    DlcBuilderFixes = 25,

    /// <summary>Set every <c>pair</c> grip of <c>arrangement</c> to <c>fingering</c>, or toggle it (<see cref="PairFingeringStep" />).</summary>
    [McpStep(typeof(PairFingeringStep))]
    PairFingering = 26,

    /// <summary>Set (<c>on</c>) or flip the chord flag <c>flag</c> on the chords of the measures (<see cref="ChordFlagStep" />).</summary>
    [McpStep(typeof(ChordFlagStep))]
    ChordFlag = 27,

    /// <summary>Ghost gems over the measures, or give them back (<c>unghost</c>, <see cref="GhostGemsStep" />).</summary>
    [McpStep(typeof(GhostGemsStep))]
    GhostGems = 28,

    /// <summary>The single notes of the measures become tapped harmonics (<see cref="TappedHarmonicStep" />).</summary>
    [McpStep(typeof(TappedHarmonicStep))]
    TappedHarmonic = 29,

    /// <summary>One arpeggio hand shape over the sounds of the measures (<see cref="GenerateArpeggioStep" />).</summary>
    [McpStep(typeof(GenerateArpeggioStep))]
    GenerateArpeggio = 30,

    /// <summary>Accept the suggested hand shapes over the measures as arpeggios (<see cref="AcceptSuggestedArpeggiosStep" />).</summary>
    [McpStep(typeof(AcceptSuggestedArpeggiosStep))]
    AcceptSuggestedArpeggios = 31,

    /// <summary>Point the tone changes <c>changes</c> or <c>positions</c> at <c>tone</c>, optionally <c>declare</c> it (<see cref="SetToneChangeToneStep" />).</summary>
    [McpStep(typeof(SetToneChangeToneStep))]
    SetToneChangeTone = 32,

    /// <summary>A tone change to <c>tone</c> at <c>at</c> or <c>ms</c>, optionally <c>declare</c> it (<see cref="AddToneChangeStep" />).</summary>
    [McpStep(typeof(AddToneChangeStep))]
    AddToneChange = 33,

    /// <summary>Move the one tone change <c>changes</c> or <c>positions</c> names to <c>at</c> or <c>ms</c> (<see cref="MoveToneChangeStep" />).</summary>
    [McpStep(typeof(MoveToneChangeStep))]
    MoveToneChange = 34,

    /// <summary>Remove the tone changes <c>changes</c> or <c>positions</c> name (<see cref="RemoveToneChangesStep" />).</summary>
    [McpStep(typeof(RemoveToneChangesStep))]
    RemoveToneChange = 35,

    /// <summary>Set the frets (<c>frets</c>, one per string, -1 = not played) of the chord at <c>at</c> (<see cref="SetChordFretsStep" />).</summary>
    [McpStep(typeof(SetChordFretsStep))]
    SetChordFrets = 36,

    /// <summary>Place a copy of the nearest chord before <c>at</c> at <c>at</c> (<see cref="RepeatPreviousChordStep" />).</summary>
    [McpStep(typeof(RepeatPreviousChordStep))]
    RepeatPreviousChord = 37,

    /// <summary>Add a chord template: <c>name</c>, <c>frets</c>, <c>fingers</c>, <c>arpeggio</c> (<see cref="AddChordTemplateStep" />).</summary>
    [McpStep(typeof(AddChordTemplateStep))]
    AddChordTemplate = 38,

    /// <summary>Edit the chord template <c>templateId</c> for every use it has (<see cref="EditChordTemplateStep" />).</summary>
    [McpStep(typeof(EditChordTemplateStep))]
    EditChordTemplate = 39,

    /// <summary>Add the event codes <c>events</c> at <c>at</c> in <c>arrangement</c> (<see cref="AddEventStep" />).</summary>
    [McpStep(typeof(AddEventStep))]
    AddEvent = 40,

    /// <summary>Set the event codes at <c>at</c> to exactly <c>events</c> (<see cref="EditEventStep" />).</summary>
    [McpStep(typeof(EditEventStep))]
    EditEvent = 41,

    /// <summary>Move the marker at <c>at</c> to <c>moveTo</c> (<see cref="MoveEventStep" />).</summary>
    [McpStep(typeof(MoveEventStep))]
    MoveEvent = 42,

    /// <summary>Take the event codes <c>events</c> (all when left out) off the marker at <c>at</c> (<see cref="RemoveEventStep" />).</summary>
    [McpStep(typeof(RemoveEventStep))]
    RemoveEvent = 43,

    /// <summary>Note <c>edits</c> on one level of <c>arrangement</c>: add, delete, move, set, copy (<see cref="NotesStep" />).</summary>
    [McpStep(typeof(NotesStep))]
    Notes = 44,

    /// <summary>Set the start and / or end of the hand shape starting at <c>at</c> (<see cref="SetHandShapeSpanStep" />).</summary>
    [McpStep(typeof(SetHandShapeSpanStep))]
    SetHandShapeSpan = 60,

    /// <summary>Split the hand shape starting at <c>at</c> at <c>splitAt</c> (<see cref="SplitHandShapeStep" />).</summary>
    [McpStep(typeof(SplitHandShapeStep))]
    SplitHandShape = 61,

    /// <summary>Merge the hand shape starting at <c>at</c> with the next one (<see cref="MergeHandShapesStep" />).</summary>
    [McpStep(typeof(MergeHandShapesStep))]
    MergeHandShapes = 62,

    /// <summary>Remove the hand shape starting at <c>at</c> (<see cref="RemoveHandShapeStep" />).</summary>
    [McpStep(typeof(RemoveHandShapeStep))]
    RemoveHandShape = 63,

    /// <summary>Make a grip (hand shape and chord template) from the notes of the measures (<see cref="GenerateGripStep" />).</summary>
    [McpStep(typeof(GenerateGripStep))]
    GenerateGrip = 64,

    /// <summary>Turn the arpeggio hand shapes of the measures, or the one at <c>at</c>, into normal grips (<see cref="ArpeggioToGripStep" />).</summary>
    [McpStep(typeof(ArpeggioToGripStep))]
    ArpeggioToGrip = 259,

    /// <summary>Store the generated show lights, replacing any with <c>overwrite</c> (<see cref="GenerateShowlightsStep" />).</summary>
    [McpStep(typeof(GenerateShowlightsStep))]
    GenerateShowlights = 45,

    /// <summary>Add a show light of type <c>light</c> at <c>at</c> or <c>ms</c> (<see cref="AddShowlightStep" />).</summary>
    [McpStep(typeof(AddShowlightStep))]
    AddShowlight = 256,

    /// <summary>Move show light <c>showlight</c> to <c>at</c> or <c>ms</c> (<see cref="MoveShowlightStep" />).</summary>
    [McpStep(typeof(MoveShowlightStep))]
    MoveShowlight = 257,

    /// <summary>Remove show light <c>showlight</c> (<see cref="RemoveShowlightStep" />).</summary>
    [McpStep(typeof(RemoveShowlightStep))]
    RemoveShowlight = 258,

    /// <summary>Mark the audio check spots of <c>arrangement</c> checked, <c>mark</c> first or all (<see cref="SetAudioCheckSpotsStep" />).</summary>
    [McpStep(typeof(SetAudioCheckSpotsStep))]
    SetAudioCheckSpots = 46,

    /// <summary>Set song metadata: title, artist, album, year, previewStart, charter, genre, version, japaneseArtist, japaneseTitle (<see cref="SetSongMetadataStep" />).</summary>
    [McpStep(typeof(SetSongMetadataStep))]
    SetSongMetadata = 47,

    /// <summary>Drag beat <c>beat</c> of <c>measure</c> to <c>toMs</c>, as the editor's beat drag does (<see cref="MoveBeatStep" />).</summary>
    [McpStep(typeof(MoveBeatStep))]
    MoveBeat = 70,

    /// <summary>The Beat dialog on beat <c>beat</c> of <c>measure</c>: <c>bpm</c>, <c>beatsInMeasure</c>, <c>noteDenominator</c>, <c>anchor</c>, the tempo point's <c>progressive</c>, <c>keepLaterBeats</c> and <c>deleteTempoPoint</c> (<see cref="SetBeatStep" />).</summary>
    [McpStep(typeof(SetBeatStep))]
    SetBeat = 71,

    /// <summary>Ramp the tempo from beat <c>start</c> to beat <c>end</c> (measure.beat), ending at <c>bpm</c>, from <c>startBpm</c> when given (<see cref="TempoRampStep" />).</summary>
    [McpStep(typeof(TempoRampStep))]
    TempoRamp = 252,

    /// <summary>Hold beat <c>beat</c> of <c>measure</c> longer, by <c>ms</c> or <c>factor</c>, keeping later beats in place on
    ///     <c>keepLaterBeats</c> (<see cref="FermataStep" />).</summary>
    [McpStep(typeof(FermataStep))]
    Fermata = 253,

    /// <summary>Make the first beat of every measure an anchor, over <c>fromMeasure</c> to <c>toMeasure</c> when given (<see cref="AnchorMeasuresStep" />).</summary>
    [McpStep(typeof(AnchorMeasuresStep))]
    AnchorMeasures = 254,

    /// <summary>Clear every beat's anchor flag, over <c>fromMeasure</c> to <c>toMeasure</c> when given (<see cref="ClearAnchorsStep" />).</summary>
    [McpStep(typeof(ClearAnchorsStep))]
    ClearAnchors = 255,

    /// <summary>Insert a beat before beat <c>beat</c> of <c>measure</c> (<see cref="InsertBeatStep" />).</summary>
    [McpStep(typeof(InsertBeatStep))]
    InsertBeat = 72,

    /// <summary>Remove beat <c>beat</c> of <c>measure</c> (<see cref="RemoveBeatStep" />).</summary>
    [McpStep(typeof(RemoveBeatStep))]
    RemoveBeat = 73,

    /// <summary>Insert <c>count</c> measures before <c>measure</c> (<see cref="InsertMeasuresStep" />).</summary>
    [McpStep(typeof(InsertMeasuresStep))]
    InsertMeasures = 74,

    /// <summary>Remove measures <c>fromMeasure</c> to <c>toMeasure</c> (<see cref="RemoveMeasuresStep" />).</summary>
    [McpStep(typeof(RemoveMeasuresStep))]
    RemoveMeasures = 75,

    /// <summary>Squash the levels of <c>arrangement</c> into one (<see cref="SquashLevelsStep" />).</summary>
    [McpStep(typeof(SquashLevelsStep))]
    SquashLevels = 76,

    /// <summary>Replace level <c>toLevel</c> of <c>arrangement</c> with a copy of level <c>fromLevel</c> (<see cref="CopyLevelStep" />).</summary>
    [McpStep(typeof(CopyLevelStep))]
    CopyLevel = 77,

    /// <summary>
    ///     Point the chords of <c>arrangement</c> in measures <c>fromMeasure</c> to <c>toMeasure</c> (or at <c>at</c>), and
    ///     the hand shapes over them, at template <c>templateId</c>; <c>onlyFromTemplateId</c> narrows it to one template
    ///     (<see cref="ApplyChordTemplateStep" />).
    /// </summary>
    [McpStep(typeof(ApplyChordTemplateStep))]
    ApplyChordTemplate = 78,

    /// <summary>Merge template <c>fromTemplateId</c> of <c>arrangement</c> into <c>intoTemplateId</c> (<see cref="MergeChordTemplateStep" />).</summary>
    [McpStep(typeof(MergeChordTemplateStep))]
    MergeChordTemplate = 79,

    /// <summary>Remove every chord template of <c>arrangement</c> nothing uses (<see cref="RemoveUnusedChordTemplatesStep" />).</summary>
    [McpStep(typeof(RemoveUnusedChordTemplatesStep))]
    RemoveUnusedChordTemplates = 80,

    /// <summary>Re-fret the sounds of <c>arrangement</c> in measures <c>fromMeasure</c> to <c>toMeasure</c> (<see cref="RefretStep" />).</summary>
    [McpStep(typeof(RefretStep))]
    Refret = 81,

    /// <summary>Double the tempo of measures <c>fromMeasure</c> to <c>toMeasure</c> (<see cref="DoubleTimeStep" />).</summary>
    [McpStep(typeof(DoubleTimeStep))]
    DoubleTime = 82,

    /// <summary>Halve the tempo of measures <c>fromMeasure</c> to <c>toMeasure</c> (<see cref="HalfTimeStep" />).</summary>
    [McpStep(typeof(HalfTimeStep))]
    HalfTime = 83,

    /// <summary>
    ///     Hand shapes over the let-ring sounds of <c>arrangement</c> in measures <c>fromMeasure</c> to <c>toMeasure</c>
    ///     (<see cref="HandShapesFromLetRingStep" />).
    /// </summary>
    [McpStep(typeof(HandShapesFromLetRingStep))]
    HandShapesFromLetRing = 84,

    /// <summary>A fret or string key (<c>shift</c>) over a run of <c>arrangement</c> (<see cref="ShiftNotesStep" />).</summary>
    [McpStep(typeof(ShiftNotesStep))]
    ShiftNotes = 85,

    /// <summary>A technique key (<c>technique</c>) over a run of <c>arrangement</c> (<see cref="NoteTechniqueStep" />).</summary>
    [McpStep(typeof(NoteTechniqueStep))]
    NoteTechnique = 86,

    /// <summary>The sounds of a run of <c>arrangement</c> nudged <c>ms</c> milliseconds (<see cref="NudgeNotesStep" />).</summary>
    [McpStep(typeof(NudgeNotesStep))]
    NudgeNotes = 87,

    /// <summary>A run of <c>arrangement</c> pasted again at <c>at</c>, optionally with a Paste special <c>mode</c> (<see cref="PasteRangeStep" />).</summary>
    [McpStep(typeof(PasteRangeStep))]
    PasteRange = 88,

    /// <summary>The chords of a run of <c>arrangement</c> take the template of the hand shape over them (<see cref="ApplyHandShapeTemplateStep" />).</summary>
    [McpStep(typeof(ApplyHandShapeTemplateStep))]
    ApplyHandShapeTemplate = 89,

    /// <summary>The suggested hand shapes over a run of <c>arrangement</c> accepted (<see cref="AcceptSuggestedHandShapesStep" />).</summary>
    [McpStep(typeof(AcceptSuggestedHandShapesStep))]
    AcceptSuggestedHandShapes = 90,

    /// <summary>The chords of a run, or at <c>at</c>, of <c>arrangement</c> take the chord <c>name</c> (<see cref="NameChordsStep" />).</summary>
    [McpStep(typeof(NameChordsStep))]
    NameChords = 91,

    /// <summary>Store the notes and chords of a run of <c>arrangement</c> as a riff called <c>name</c> (<see cref="CaptureRiffStep" />).</summary>
    [McpStep(typeof(CaptureRiffStep))]
    CaptureRiff = 92,

    /// <summary>Paste the riff <c>riff</c> (or the one riff called <c>name</c>) at <c>at</c> of <c>arrangement</c> (<see cref="PasteRiffStep" />).</summary>
    [McpStep(typeof(PasteRiffStep))]
    PasteRiff = 93,

    /// <summary>Rename the riff <c>riff</c> to <c>name</c> in the riff library (<see cref="RenameRiffStep" />).</summary>
    [McpStep(typeof(RenameRiffStep))]
    RenameRiff = 94,

    /// <summary>Delete the riff <c>riff</c> from the riff library (<see cref="DeleteRiffStep" />).</summary>
    [McpStep(typeof(DeleteRiffStep))]
    DeleteRiff = 95,

    // Project-level edits start at 100, clear of the values other step families take.

    /// <summary>Add an annotation with <c>text</c> and <c>kind</c> at <c>at</c> or <c>ms</c> (<see cref="AddAnnotationStep" />).</summary>
    [McpStep(typeof(AddAnnotationStep))]
    AddAnnotation = 100,

    /// <summary>Change the <c>text</c> and / or <c>kind</c> of annotation <c>annotation</c> (<see cref="EditAnnotationStep" />).</summary>
    [McpStep(typeof(EditAnnotationStep))]
    EditAnnotation = 101,

    /// <summary>Mark annotation <c>annotation</c> resolved, or open with <c>resolved</c> false (<see cref="ResolveAnnotationStep" />).</summary>
    [McpStep(typeof(ResolveAnnotationStep))]
    ResolveAnnotation = 102,

    /// <summary>Delete annotation <c>annotation</c> (<see cref="DeleteAnnotationStep" />).</summary>
    [McpStep(typeof(DeleteAnnotationStep))]
    DeleteAnnotation = 103,

    /// <summary>Set bookmark <c>slot</c> to <c>at</c> or <c>ms</c> (<see cref="SetBookmarkStep" />).</summary>
    [McpStep(typeof(SetBookmarkStep))]
    SetBookmark = 104,

    /// <summary>Empty bookmark <c>slot</c> (<see cref="ClearBookmarkStep" />).</summary>
    [McpStep(typeof(ClearBookmarkStep))]
    ClearBookmark = 105,

    /// <summary>Ignore the warning <c>code</c> at <c>at</c> (measure.beat) or <c>ms</c> (and <c>level</c>) of <c>arrangement</c> (<see cref="IgnoreFindingStep" />).</summary>
    [McpStep(typeof(IgnoreFindingStep))]
    IgnoreFinding = 106,

    /// <summary>List the ignored warning <c>code</c> at <c>at</c> (measure.beat) or <c>ms</c> (and <c>level</c>) of <c>arrangement</c> again (<see cref="UnignoreFindingStep" />).</summary>
    [McpStep(typeof(UnignoreFindingStep))]
    UnignoreFinding = 107,

    /// <summary>
    ///     Change <c>name</c>, <c>tuning</c>, <c>capo</c>, <c>centOffset</c>, <c>type</c> or <c>subtype</c> of
    ///     <c>arrangement</c> (<see cref="SetArrangementSettingsStep" />).
    /// </summary>
    [McpStep(typeof(SetArrangementSettingsStep))]
    SetArrangementSettings = 108,

    /// <summary>Add an empty arrangement, with any of the settings fields (<see cref="AddArrangementStep" />).</summary>
    [McpStep(typeof(AddArrangementStep))]
    AddArrangement = 109,

    /// <summary>Delete <c>arrangement</c>; never the last (<see cref="DeleteArrangementStep" />).</summary>
    [McpStep(typeof(DeleteArrangementStep))]
    DeleteArrangement = 110,

    /// <summary>
    ///     Copy <c>arrangement</c> into a new one in <c>tuning</c> (offsets per string; the count sets the strings), with an
    ///     optional <c>name</c> (<see cref="ConvertArrangementTuningStep" />).
    /// </summary>
    [McpStep(typeof(ConvertArrangementTuningStep))]
    ConvertArrangementTuning = 111,

    /// <summary>
    ///     Copy the phrase iteration of <c>arrangement</c> (and <c>level</c>) that starts <c>at</c> over every other
    ///     iteration of that phrase (<see cref="PropagatePhraseStep" />).
    /// </summary>
    [McpStep(typeof(PropagatePhraseStep))]
    PropagatePhrase = 120,

    /// <summary>Put the section <c>section</c> (and <c>phrase</c>) at the beat <c>at</c> of <c>arrangement</c> (<see cref="StampSectionStep" />).</summary>
    [McpStep(typeof(StampSectionStep))]
    StampSection = 121,

    /// <summary>Rename the section <c>section</c> to <c>name</c> in every arrangement (<see cref="RenameSectionStep" />).</summary>
    [McpStep(typeof(RenameSectionStep))]
    RenameSection = 122,

    /// <summary>Delete the section <c>section</c> from every arrangement (<see cref="DeleteSectionStep" />).</summary>
    [McpStep(typeof(DeleteSectionStep))]
    DeleteSection = 123,

    /// <summary>Align the beat grid to the notes by <c>offsetMs</c>, or by the suggested move (<see cref="AlignBeatGridStep" />).</summary>
    [McpStep(typeof(AlignBeatGridStep))]
    AlignBeatGrid = 140,

    /// <summary>Apply an estimated tempo <c>bpm</c> from the beat nearest <c>fromMs</c> (<see cref="ApplyBpmEstimateStep" />).</summary>
    [McpStep(typeof(ApplyBpmEstimateStep))]
    ApplyBpmEstimate = 141,

    /// <summary>Fit the grid to the recording with analysis <c>alignment</c> and its <c>sections</c> (<see cref="AlignToRecordingStep" />).</summary>
    [McpStep(typeof(AlignToRecordingStep))]
    AlignToRecording = 142,

    /// <summary>Lock (<c>locked</c> true) or unlock the beat map (<see cref="LockBeatMapStep" />).</summary>
    [McpStep(typeof(LockBeatMapStep))]
    LockBeatMap = 143,

    /// <summary>Set the silence new projects start with to <c>seconds</c> (<see cref="SetDefaultStartSilenceStep" />).</summary>
    [McpStep(typeof(SetDefaultStartSilenceStep))]
    SetDefaultStartSilence = 144,

    /// <summary>Delete template <c>templateId</c> of <c>arrangement</c>, refused while in use (<see cref="DeleteChordTemplateStep" />).</summary>
    [McpStep(typeof(DeleteChordTemplateStep))]
    DeleteChordTemplate = 180,

    /// <summary>
    ///     Give the uses of template <c>templateId</c> that start in measures <c>fromMeasure</c> to <c>toMeasure</c>, at
    ///     <c>at</c> or at <c>positions</c> a copy of their own (<see cref="SplitChordTemplateStep" />).
    /// </summary>
    [McpStep(typeof(SplitChordTemplateStep))]
    SplitChordTemplate = 181,

    /// <summary>Pin (<c>on</c> true) or unpin template <c>templateId</c> (<see cref="SetChordTemplatePinnedStep" />).</summary>
    [McpStep(typeof(SetChordTemplatePinnedStep))]
    SetChordTemplatePinned = 182,

    /// <summary>Name template <c>templateId</c> with a suggested name, <c>name</c> or the first (<see cref="ApplySuggestedChordNameStep" />).</summary>
    [McpStep(typeof(ApplySuggestedChordNameStep))]
    ApplySuggestedChordName = 183,

    /// <summary>
    ///     Point the uses of template <c>templateId</c> in measures <c>fromMeasure</c> to <c>toMeasure</c> (or at
    ///     <c>at</c>) at <c>intoTemplateId</c>, a shape that contains it (<see cref="ApplyContainingShapeStep" />).
    /// </summary>
    [McpStep(typeof(ApplyContainingShapeStep))]
    ApplyContainingShape = 184,

    /// <summary>Add a syllable to <c>vocals</c> at <c>at</c>, optional <c>end</c> and <c>text</c> (<see cref="AddLyricStep" />).</summary>
    [McpStep(typeof(AddLyricStep))]
    AddLyric = 160,

    /// <summary>Move the syllable at <c>at</c> to <c>moveTo</c> (<see cref="MoveLyricStep" />).</summary>
    [McpStep(typeof(MoveLyricStep))]
    MoveLyric = 161,

    /// <summary>Set the <c>end</c> of the syllable at <c>at</c> (<see cref="ResizeLyricStep" />).</summary>
    [McpStep(typeof(ResizeLyricStep))]
    ResizeLyric = 162,

    /// <summary>Set the <c>text</c> of the syllable at <c>at</c> (<see cref="SetLyricTextStep" />).</summary>
    [McpStep(typeof(SetLyricTextStep))]
    SetLyricText = 163,

    /// <summary>Clear the review marks of the syllable at <c>at</c> (<see cref="MarkLyricReviewedStep" />).</summary>
    [McpStep(typeof(MarkLyricReviewedStep))]
    MarkLyricReviewed = 164,

    /// <summary>Set (<c>on</c>) whether a line ends at the syllable at <c>at</c> (<see cref="SetLyricPhraseEndStep" />).</summary>
    [McpStep(typeof(SetLyricPhraseEndStep))]
    SetLyricPhraseEnd = 165,

    /// <summary>Set (<c>on</c>) whether the syllable at <c>at</c> is a word part, joining a line (<see cref="SetLyricWordPartStep" />).</summary>
    [McpStep(typeof(SetLyricWordPartStep))]
    SetLyricWordPart = 166,

    /// <summary>Close the gaps inside the lines of <c>vocals</c> (<see cref="CloseLyricGapsStep" />).</summary>
    [McpStep(typeof(CloseLyricGapsStep))]
    CloseLyricGaps = 167,

    /// <summary>Add an empty vocal track, optional <c>name</c> and <c>color</c> (<see cref="AddVocalTrackStep" />).</summary>
    [McpStep(typeof(AddVocalTrackStep))]
    AddVocalTrack = 168,

    /// <summary>Delete the vocal track <c>vocals</c> (<see cref="RemoveVocalTrackStep" />).</summary>
    [McpStep(typeof(RemoveVocalTrackStep))]
    RemoveVocalTrack = 169,

    /// <summary>Set the <c>name</c> and / or <c>color</c> of <c>vocals</c> (<see cref="SetVocalTrackStyleStep" />).</summary>
    [McpStep(typeof(SetVocalTrackStyleStep))]
    SetVocalTrackStyle = 170,

    /// <summary>Replace the <c>lines</c> of <c>vocals</c> (<see cref="SetVocalPhrasesStep" />).</summary>
    [McpStep(typeof(SetVocalPhrasesStep))]
    SetVocalPhrases = 171,

    /// <summary>Turn the slide-in marks of <c>arrangement</c> in measures <c>fromMeasure</c> to <c>toMeasure</c> into real slides (<see cref="SlideInToSlideStep" />).</summary>
    [McpStep(typeof(SlideInToSlideStep))]
    SlideInToSlide = 172,

    /// <summary>
    ///     The Mixer tab's Playing style card for the rules <c>arrangement</c> plays by (guitar or bass): <c>handShapesRing</c>,
    ///     <c>holdSingleNoteGaps</c>, <c>singleNoteGap</c>, <c>holdChordGaps</c>, <c>chordGap</c>, or <c>reset</c> (<see cref="SetSynthPlayStyleStep" />).
    /// </summary>
    [McpStep(typeof(SetSynthPlayStyleStep))]
    SetSynthPlayStyle = 200,

    /// <summary>Merge a Rocksmith XML file (an arrangement, vocals or show lights) at <c>path</c> into the project (<see cref="ImportRsXmlStep" />).</summary>
    [McpStep(typeof(ImportRsXmlStep))]
    ImportRsXml = 220,

    /// <summary>Set dlcKey, artistSort, titleSort, albumSort or cover, the package fields of the Song metadata dialog (<see cref="SetPackageMetadataStep" />).</summary>
    [McpStep(typeof(SetPackageMetadataStep))]
    SetPackageMetadata = 221,

    /// <summary>Add tracks of the Guitar Pro file at <c>path</c> as new arrangements, or with <c>arrangement</c> one track's notes into that arrangement (<see cref="ImportGuitarProStep" />).</summary>
    [McpStep(typeof(ImportGuitarProStep))]
    ImportGuitarPro = 222,

    /// <summary>Add the notes of the MIDI file at <c>path</c> as a new draft arrangement (<see cref="ImportMidiStep" />).</summary>
    [McpStep(typeof(ImportMidiStep))]
    ImportMidi = 223,

    /// <summary>Attach the audio file at <c>path</c> as the song audio, on Apply (<see cref="AttachAudioStep" />).</summary>
    [McpStep(typeof(AttachAudioStep))]
    AttachAudio = 224,

    /// <summary>Open File ▸ Audio from YouTube with <c>url</c> filled in, on Apply (<see cref="AttachYoutubeAudioStep" />).</summary>
    [McpStep(typeof(AttachYoutubeAudioStep))]
    AttachYoutubeAudio = 225,

    /// <summary>Separate the song's stems on Apply, refused when the song has any stem archive; the <c>separate_stems</c> tool makes it (<see cref="SeparateStemsStep" />).</summary>
    [McpStep(typeof(SeparateStemsStep))]
    SeparateStems = 226,

    /// <summary>Record the Guitar Pro file at <c>path</c> as the project's tab for <c>get_tab</c>; no chart data changes (<see cref="AttachTabStep" />).</summary>
    [McpStep(typeof(AttachTabStep))]
    AttachTab = 227,

    /// <summary>Add the phrase <c>name</c> on the beat <c>at</c> of <c>arrangement</c> (<see cref="AddPhraseStep" />).</summary>
    [McpStep(typeof(AddPhraseStep))]
    AddPhrase = 240,

    /// <summary>Remove the phrase <c>name</c> at <c>at</c>, quoting its name or by <c>at</c> alone (<see cref="RemovePhraseStep" />).</summary>
    [McpStep(typeof(RemovePhraseStep))]
    RemovePhrase = 241,

    /// <summary>Add the section <c>name</c> on the bar line <c>at</c> (<see cref="AddSectionStep" />).</summary>
    [McpStep(typeof(AddSectionStep))]
    AddSection = 242,

    /// <summary>Remove the section <c>name</c> at <c>at</c>, quoting its name or by <c>at</c> alone (<see cref="RemoveSectionStep" />).</summary>
    [McpStep(typeof(RemoveSectionStep))]
    RemoveSection = 243,

    /// <summary>Put an anchor on fret <c>fret</c> (optional <c>width</c>) at <c>at</c> of <c>level</c> (<see cref="SetAnchorStep" />).</summary>
    [McpStep(typeof(SetAnchorStep))]
    SetAnchor = 244,

    /// <summary>Move the anchor at <c>at</c> to <c>moveTo</c> (<see cref="MoveAnchorStep" />).</summary>
    [McpStep(typeof(MoveAnchorStep))]
    MoveAnchor = 245,

    /// <summary>Delete the anchor at <c>at</c> (<see cref="RemoveAnchorStep" />).</summary>
    [McpStep(typeof(RemoveAnchorStep))]
    RemoveAnchor = 246,

    /// <summary>Set the <c>width</c> of the anchor at <c>at</c> (<see cref="SetAnchorWidthStep" />).</summary>
    [McpStep(typeof(SetAnchorWidthStep))]
    SetAnchorWidth = 247,

    /// <summary>Set the <c>tones</c> list and / or <c>default</c> tone of <c>arrangement</c> (<see cref="SetArrangementTonesStep" />).</summary>
    [McpStep(typeof(SetArrangementTonesStep))]
    SetArrangementTones = 248,

    /// <summary>Replace <c>fromTone</c> with <c>tone</c> everywhere in <c>arrangement</c> (<see cref="ReplaceToneInArrangementStep" />).</summary>
    [McpStep(typeof(ReplaceToneInArrangementStep))]
    ReplaceToneInArrangement = 249,

    /// <summary>Take every link out of <c>arrangements</c>, or out of the whole project when left out (<see cref="UnlinkAllStep" />).</summary>
    [McpStep(typeof(UnlinkAllStep))]
    UnlinkAll = 250,

    /// <summary>The Fix of every finding <c>code</c> in <c>arrangement</c>, optionally <c>fromMeasure</c> to <c>toMeasure</c> (<see cref="FixAllStep" />).</summary>
    [McpStep(typeof(FixAllStep))]
    FixAll = 251,

    /// <summary>Lay out the whole structure of <c>arrangement</c> from <c>rows</c> of <c>at</c>, <c>name</c> and optional <c>phraseOnly</c>, optionally <c>replace</c>ing its markers (<see cref="SetStructureStep" />).</summary>
    [McpStep(typeof(SetStructureStep))]
    SetStructure = 260,

    /// <summary>Replace the FHP anchors of measures <c>fromMeasure</c> to <c>toMeasure</c> with the smallest set the charting rules allow (<see cref="SuggestAnchorsStep" />).</summary>
    [McpStep(typeof(SuggestAnchorsStep))]
    SuggestAnchors = 261,

    /// <summary>Copy bar <c>fromMeasure</c> of <c>arrangement</c> onto every bar that nearly repeats it, optionally <c>editedNotesOnly</c> and <c>link</c> (<see cref="CopyToNearRepeatsStep" />).</summary>
    [McpStep(typeof(CopyToNearRepeatsStep))]
    CopyToNearRepeats = 262
}

/// <summary>The kinds of annotation the Annotations panel offers.</summary>
internal enum AnnotationKindArg
{
    /// <summary>A note.</summary>
    Note = 0,

    /// <summary>A reminder.</summary>
    Reminder = 1,

    /// <summary>A mark.</summary>
    Mark = 2
}

/// <summary>The arrangement types the settings dialog offers for a guitar or bass arrangement.</summary>
internal enum ArrangementTypeArg
{
    /// <summary>Combo.</summary>
    Combo = 0,

    /// <summary>Rhythm.</summary>
    Rhythm = 1,

    /// <summary>Lead.</summary>
    Lead = 2,

    /// <summary>Bass.</summary>
    Bass = 3
}

/// <summary>The arrangement subtypes the settings dialog offers.</summary>
internal enum ArrangementSubtypeArg
{
    /// <summary>Main.</summary>
    Main = 0,

    /// <summary>Bonus.</summary>
    Bonus = 1,

    /// <summary>Alternate.</summary>
    Alternate = 2
}

/// <summary>A vocal track a lyric step names: its index AND its name, as <c>get_lyrics</c> lists them.</summary>
internal sealed record VocalTrackRef(int VocalTrack, string VocalTrackName);

/// <summary>One syllable of a <c>setVocalPhrases</c> line: grid positions, text (trailing <c>-</c> = word part), optional pitch.</summary>
internal sealed record LyricSyllableArg(string At, string End, string Text, int? Note = null);

/// <summary>The two-string grips a <c>pairFingering</c> step may set.</summary>
internal enum PairArg
{
    /// <summary>Root and fifth on adjacent strings, two frets apart.</summary>
    PowerChord = 0,

    /// <summary>Root and octave with one string between, two frets apart.</summary>
    TwoFretOctave = 1
}

/// <summary>The fingerings a <c>pairFingering</c> step may set.</summary>
internal enum PairFingeringArg
{
    /// <summary><c>1·3</c>, index and ring.</summary>
    IndexRing = 0,

    /// <summary><c>1·4</c>, index and pinky.</summary>
    IndexPinky = 1
}

/// <summary>The chord flags a <c>chordFlag</c> step may set.</summary>
internal enum ChordFlagArg
{
    /// <summary>Split: the chord is played as its single notes.</summary>
    Split = 0,

    /// <summary>Only box: the chord shows its box and no notes.</summary>
    OnlyBox = 1,

    /// <summary>Pass other notes.</summary>
    PassOtherNotes = 2
}

/// <summary>The groups of a <c>fixChart</c> step: Auto-fix arrangements, Improve chart, or both.</summary>
internal enum FixChartGroupArg
{
    /// <summary>The errors group (Auto-fix arrangements).</summary>
    Errors = 0,

    /// <summary>The polish group (Improve chart).</summary>
    Polish = 1,

    /// <summary>Both, errors first.</summary>
    Both = 2
}

/// <summary>The export finding fixes an <c>exportFix</c> step may run.</summary>
internal enum ExportFixArg
{
    /// <summary>The auto-fix pipeline on the arrangement.</summary>
    AutoFix = 0,

    /// <summary>Fret-hand positions before each level's first anchor (none moved).</summary>
    FillFhp = 1,

    /// <summary>COUNT and END phrases and noguitar sections over silences.</summary>
    GenerateStructure = 2
}

/// <summary>A run of whole measures in one arrangement: <c>fromMeasure</c> to <c>toMeasure</c>, 1-based and inclusive.</summary>
internal sealed record StructureRowArg(string At, string Name, bool? PhraseOnly = null);

/// <summary>One link run of a step.</summary>
internal sealed record LinkRunArg(int Arrangement, string ArrangementName, int FromMeasure, int ToMeasure);

/// <summary>
///     One edit of a <c>notes</c> step. Positions are grid spellings (<c>measure.beat</c>, <c>+n/d</c>); <c>string</c>
///     counts from 0 (the lowest string). Each kind takes only its own fields (<see cref="NoteEdit" />).
/// </summary>
internal sealed record NoteEditArg(
    NoteEditKind Kind,
    string At,
    int? String = null,
    int? Fret = null,
    string? EndAt = null,
    NoteTechniques? Techniques = null,
    string? NewAt = null,
    int? NewString = null,
    int? NewFret = null,
    string? Through = null,
    string? PasteAt = null,
    int? TemplateId = null,
    int? Chord = null);

/// <summary>An arrangement a step names: its index AND its name.</summary>
internal sealed record ArrangementRef(int Arrangement, string ArrangementName);

/// <summary>
///     Every chart step's fields in one flat object: only the input schema propose_steps shows (its field order is
///     frozen by the wire golden file). Nothing decodes into it; each step decodes into its own contract
///     (<see cref="ChartStepArg" />), whose <see cref="ChartStepArg.Plan" /> makes the registry step.
/// </summary>
internal sealed record StepSchema(
    OperationStepOp Op,
    ArrangementRef? From = null,
    ArrangementRef? To = null,
    double? OffsetMs = null,
    double? FirstMeasureAtMs = null,
    int? Count = null,
    bool? AtStart = null,
    int? FromMeasure = null,
    int? ToMeasure = null,
    double? Bpm = null,
    double? Seconds = null,
    LinkRunArg[]? Runs = null,
    ArrangementRef[]? Arrangements = null,
    string? Group = null,
    string? GroupId = null,
    string? Name = null,
    ArrangementRef? Arrangement = null,
    FixChartGroupArg? Groups = null,
    ExportFixArg? Fix = null,
    int? Level = null,
    bool? Big = null,
    string? Code = null,
    double? Ms = null,
    bool? Alternative = null,
    PairArg? Pair = null,
    PairFingeringArg? Fingering = null,
    ChordFlagArg? Flag = null,
    bool? On = null,
    bool? Unghost = null,
    int[]? Changes = null,
    string[]? Positions = null,
    string? At = null,
    string? Tone = null,
    bool? Declare = null,
    string? MoveTo = null,
    string[]? Events = null,
    NoteEditArg[]? Edits = null,
    int[]? Frets = null,
    int[]? Fingers = null,
    int? TemplateId = null,
    bool? Arpeggio = null,
    string? Start = null,
    string? End = null,
    string? SplitAt = null,
    AudioCheckMark? Mark = null,
    string? Title = null,
    string? Artist = null,
    string? Album = null,
    string? Year = null,
    string? PreviewStart = null,
    string? Charter = null,
    string? Genre = null,
    string? Version = null,
    string? JapaneseArtist = null,
    string? JapaneseTitle = null,
    int? Measure = null,
    int? Beat = null,
    double? ToMs = null,
    int? BeatsInMeasure = null,
    int? NoteDenominator = null,
    bool? Anchor = null,
    int? FromLevel = null,
    int? ToLevel = null,
    int? OnlyFromTemplateId = null,
    int? FromTemplateId = null,
    int? IntoTemplateId = null,
    string? Text = null,
    AnnotationKindArg? Kind = null,
    int? Annotation = null,
    bool? Resolved = null,
    int? Slot = null,
    ArrangementTypeArg? Type = null,
    ArrangementSubtypeArg? Subtype = null,
    int? Capo = null,
    double? CentOffset = null,
    int[]? Tuning = null,
    string? Section = null,
    string? Phrase = null,
    VocalTrackRef? Vocals = null,
    string? Color = null,
    LyricSyllableArg[][]? Lines = null,
    bool? HandShapesRing = null,
    bool? HoldSingleNoteGaps = null,
    int? SingleNoteGap = null,
    bool? HoldChordGaps = null,
    int? ChordGap = null,
    bool? Reset = null,
    string? Path = null,
    string? DlcKey = null,
    string? ArtistSort = null,
    string? TitleSort = null,
    string? AlbumSort = null,
    string? Cover = null,
    double? FromMs = null,
    string? Alignment = null,
    int[]? Sections = null,
    bool? Locked = null,
    NoteShift? Shift = null,
    NoteRangeTechnique? Technique = null,
    PasteSpecialMode? Mode = null,
    string? Riff = null,
    string? Url = null,
    int[]? Tracks = null,
    int? Track = null,
    bool? ReplaceGrid = null,
    bool? IncludeDrums = null,
    int? Fret = null,
    int? Width = null,
    string[]? Tones = null,
    string? Default = null,
    string? FromTone = null,
    string? TemplateFrets = null,
    string? OnlyFromTemplateFrets = null,
    string? FromTemplateFrets = null,
    string? IntoTemplateFrets = null,
    bool? SplitHandShapesAtMarkers = null,
    bool? EmptyPhrasesNoguitar = null,
    bool? RestateAnchors = null,
    CopyEditsFeature[]? Features = null,
    double? Factor = null,
    bool? KeepLaterBeats = null,
    bool? Progressive = null,
    bool? DeleteTempoPoint = null,
    double? StartBpm = null,
    string? Light = null,
    int? Showlight = null,
    bool? Overwrite = null,
    StructureRowArg[]? Rows = null,
    bool? Replace = null,
    string? Reason = null,
    bool? FitToTarget = null,
    bool? KeepTab = null,
    bool? EditedNotesOnly = null,
    bool? Link = null);

/// <summary>The markers with event codes, sections or phrases in a range (measures or ms), with a paging cursor.</summary>
internal sealed record EventsArgs(
    int Arrangement,
    string ArrangementName,
    int? FromMeasure = null,
    int? ToMeasure = null,
    double? FromMs = null,
    double? ToMs = null,
    string? Cursor = null);

/// <summary>The vocal track whose syllables <c>get_lyrics</c> shows (none = the first), with a paging cursor.</summary>
internal sealed record LyricsArgs(int? VocalTrack = null, string? VocalTrackName = null, string? Cursor = null);

/// <summary>The link groups, with a paging cursor.</summary>
internal sealed record LinkGroupsArgs(string? Cursor = null);

/// <summary>The arrangements to search for link candidates (none = all but vocals), with a paging cursor.</summary>
internal sealed record LinkSuggestionsArgs(ArrangementRef[]? Arrangements = null, string? Cursor = null);

/// <summary>The part of the song audio a tempo estimate listens to: the whole song, or <c>fromMs</c> to <c>toMs</c>.</summary>
internal sealed record EstimateBpmArgs(double? FromMs = null, double? ToMs = null);

/// <summary>
///     The part of the grid a recording alignment fits: the whole song, from measure <c>fromMeasure</c> on, or
///     <c>fromMs</c> to <c>toMs</c>; <c>keepAnchors</c> keeps anchor beats where they are (the dialog's default).
/// </summary>
internal sealed record RecordingAlignmentArgs(int? FromMeasure = null, double? FromMs = null, double? ToMs = null, bool KeepAnchors = true);

/// <summary>
///     Chart steps run in order as one undo step, quoting the project's revision from <c>get_project</c>. With
///     <c>skipFailingSteps</c> the steps that cannot run are left out and listed, and the rest are held. <c>base</c> is a
///     held proposal's id: the steps are checked on the chart as it will be once that one is applied (it must go in first).
/// </summary>
internal sealed record ProposeStepsArgs(long ProjectRevision, ChartStepArg[] Steps, bool? DryRun = null, bool? SkipFailingSteps = null, string? Base = null);

/// <summary>An applied proposal to take back, by its id.</summary>
internal sealed record RevertArgs(string Id);

/// <summary>How long the charter must have left the chart alone (quietMs) and the most to wait (timeoutMs).</summary>
internal sealed record WaitIdleArgs(int? QuietMs = null, int? TimeoutMs = null);

/// <summary>The .dcsong export: lossless FLAC instead of Opus, and whether the song's separated stems go in.</summary>
internal sealed record ExportDcSongArgs(bool? Lossless = null, bool? Stems = null);

/// <summary>Stem separation as a proposal: the project revision from get_project.</summary>
internal sealed record SeparateStemsArgs(long ProjectRevision, bool? DryRun = null);

/// <summary>The input schema propose_steps shows: <see cref="ProposeStepsArgs" /> with every step as one flat object.</summary>
internal sealed record ProposeStepsShape(long ProjectRevision, StepSchema[] Steps, bool? DryRun = null, bool? SkipFailingSteps = null, string? Base = null);

/// <summary>
///     A step's op alone, read before the steps themselves so an unknown, null or missing op is refused in the words it
///     always was (the name is part of those words).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
internal sealed record OperationStepArg(OperationStepOp Op);

/// <summary>The steps of a propose_steps or apply_scratch_steps call, read for their ops alone.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
internal sealed record StepOpProbe(OperationStepArg[] Steps);
