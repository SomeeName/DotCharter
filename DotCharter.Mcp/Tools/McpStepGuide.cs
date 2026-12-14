using Op = DotCharter.Mcp.Tools.OperationStepOp;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     What <c>describe_op</c> says about each step beyond the registry's one sentence: what each field means, the
///     limits, and the notes a whole family of steps shares. It is kept out of the <c>propose_steps</c> description,
///     which every AI app loads in every session; an app asks for one step when it needs it.
/// </summary>
internal static class McpStepGuide
{
    private static readonly Op[] GridSteps =
    [
        Op.MoveGrid, Op.AddMeasures, Op.SetTempo, Op.AddSilence, Op.MoveBeat, Op.SetBeat, Op.TempoRamp, Op.Fermata, Op.AnchorMeasures, Op.ClearAnchors,
        Op.InsertBeat, Op.RemoveBeat, Op.InsertMeasures, Op.RemoveMeasures
    ];

    private static readonly Op[] TemplateSteps =
    [
        Op.ApplyChordTemplate, Op.MergeChordTemplate, Op.RemoveUnusedChordTemplates, Op.EditChordTemplate, Op.DeleteChordTemplate, Op.SplitChordTemplate,
        Op.SetChordTemplatePinned, Op.ApplySuggestedChordName, Op.ApplyContainingShape
    ];

    private static readonly Op[] ChordSpanSteps = [Op.PowerChord, Op.MergeIntoChords, Op.SplitChords, Op.MutedStrumsToChords, Op.SlideInToSlide];

    private static readonly Op[] GripSteps = [Op.PairFingering, Op.ChordFlag, Op.GhostGems, Op.TappedHarmonic, Op.GenerateArpeggio, Op.AcceptSuggestedArpeggios];

    private static readonly Op[] ToneChangeSteps = [Op.SetToneChangeTone, Op.AddToneChange, Op.MoveToneChange, Op.RemoveToneChange, Op.ReplaceToneInArrangement];

    private static readonly Op[] RangeKeySteps =
        [Op.ShiftNotes, Op.NoteTechnique, Op.NudgeNotes, Op.PasteRange, Op.ApplyHandShapeTemplate, Op.AcceptSuggestedHandShapes, Op.NameChords];

    private static readonly Op[] StructureSteps =
    [
        Op.AddPhrase, Op.RemovePhrase, Op.SetStructure, Op.AddSection, Op.RemoveSection, Op.SetAnchor, Op.MoveAnchor, Op.RemoveAnchor, Op.SetAnchorWidth,
        Op.SetArrangementTones
    ];

    private static readonly Op[] LyricSteps =
    [
        Op.AddLyric, Op.MoveLyric, Op.ResizeLyric, Op.SetLyricText, Op.MarkLyricReviewed, Op.SetLyricPhraseEnd, Op.SetLyricWordPart, Op.CloseLyricGaps,
        Op.AddVocalTrack, Op.RemoveVocalTrack, Op.SetVocalTrackStyle, Op.SetVocalPhrases
    ];

    private static readonly Op[] ProjectSteps =
    [
        Op.AddAnnotation, Op.EditAnnotation, Op.ResolveAnnotation, Op.DeleteAnnotation, Op.SetBookmark, Op.ClearBookmark, Op.IgnoreFinding,
        Op.UnignoreFinding, Op.SetArrangementSettings, Op.AddArrangement, Op.DeleteArrangement,
        Op.ConvertArrangementTuning
    ];

    // Notes a family of steps shares; describe_op shows each one beside every step it names.
    private static readonly (string Note, Op[] Steps)[] Notes =
    [
        ("Grid steps are refused on a locked beat map, when a beat would go before 0:00, and outside 20 to 400 BPM.", GridSteps),
        ("Link steps: runs are {arrangement, arrangementName, fromMeasure, toMeasure}, whole measures, 1-based.",
            [Op.CreateLink, Op.AddLinkPlacement, Op.Unlink]),
        ("Fix and generator steps are the editor's own tools; nothing is made from audio.",
            [Op.FixChart, Op.ExportFix, Op.GenerateHandShapes, Op.GenerateFhp, Op.GenerateLevels, Op.FixFinding, Op.FixAll, Op.GenerateFingerings, Op.GenerateFhpRange, Op.SuggestAnchors, Op.DlcBuilderFixes]),
        ("Chord steps are the editor's own conversions, over measures fromMeasure to toMeasure of one arrangement on one level, the hardest when level is left out.",
            ChordSpanSteps),
        ("Grip and hand-shape steps are the editor's own verbs.", GripSteps),
        ("A tone change is named by changes, its indexes from get_tone_changes, or by positions; tone is a project tone key from get_tones; a tone the " +
         "arrangement does not declare is refused unless declare is true, which puts it in the first free slot A to D as Auto-fix does. A tone change on a " +
         "note's onset or another new finding refuses the proposal.", ToneChangeSteps),
        ("Event steps use the Event dialog's own codes: B0 and B1 ticks, e0 e1 e2 crowd speed, E3 D3 E13 applause; read them first with get_events; " +
         "positions are measure.beat on a whole beat. An unknown code is refused with unknown-event.", [Op.AddEvent, Op.EditEvent, Op.MoveEvent, Op.RemoveEvent]),
        ("A beat is named by measure and beat, 1-based, as get_beats lists them.", [Op.MoveBeat, Op.SetBeat, Op.InsertBeat, Op.RemoveBeat]),
        ("A selection key over a run of measures: arrangement, level, fromMeasure, toMeasure.", RangeKeySteps),
        ("Hand shape steps are the editor's own bar edits; read the bars first with get_hand_shapes; at, start, end and splitAt are measure.beat " +
         "positions, level left out is the hardest. An unknown bar is refused with unknown-hand-shape.",
            [Op.SetHandShapeSpan, Op.SplitHandShape, Op.MergeHandShapes, Op.RemoveHandShape, Op.GenerateGrip, Op.ArpeggioToGrip]),
        ("Read get_chord_templates first. Every templateId, onlyFromTemplateId, fromTemplateId and intoTemplateId names the template as it was before " +
         "the proposal's first step, so a step that renumbers templates does not move a later step onto another shape, and one an earlier step removed " +
         "is refused with unknown-template. Each may be given as templateFrets, onlyFromTemplateFrets, fromTemplateFrets or intoTemplateFrets instead, " +
         "the frets as x-2-4-4-x-x, lowest string first, refused with template-ambiguous when two templates have them.", TemplateSteps),
        ("Project steps are the editor's own edits; read get_annotations, get_bookmarks, get_findings and get_project first.", ProjectSteps),
        ("An audio command is the ONLY step of its proposal; nothing runs while it waits, the app runs its own command when the charter applies it, " +
         "and it cannot be undone.", [Op.AttachAudio, Op.AttachYoutubeAudio, Op.SeparateStems]),
        ("Tempo map tools: read the suggestion first.", [Op.AlignBeatGrid, Op.ApplyBpmEstimate, Op.AlignToRecording]),
        ("One proposal can split a hand shape, add a phrase and its section and fix anchors at several spots. Refused with anchor-placement (no anchor " +
         "at at, or one already at moveTo), anchor-below-capo, anchor-range, off-grid, conflict (the marker is already there) or unknown-marker.",
            StructureSteps),
        ("Read get_lyrics first; vocals is {vocalTrack, vocalTrackName}; a syllable is named by at, its start as get_lyrics spells it; these are the " +
         "Lyrics inspector's own edits. Refused with unknown-vocal-track, unknown-lyric (no syllable starts at at), overlap or malformed. Tap-sync needs " +
         "the song heard and is not a step.", LyricSteps),
        ("A riff step reads and changes the charter's riff library (get_riffs), kept outside any chart.", [Op.CaptureRiff, Op.PasteRiff, Op.RenameRiff, Op.DeleteRiff])
    ];

    /// <summary>The step's own detail: its fields and what each means, its limits and its refusals.</summary>
    public static string Detail(Op op) => McpStepDetails.Text.TryGetValue(op, out var text) ? text : "";

    /// <summary>The notes the step's family shares, in a fixed order.</summary>
    public static IReadOnlyList<string> NotesOf(Op op) => [.. Notes.Where(n => n.Steps.Contains(op)).Select(n => n.Note)];
}
