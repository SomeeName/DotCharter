using System.Text.Json;
using System.Text.Json.Serialization;
using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     One chart step as a client sends it: the <c>op</c> picks the contract, and the contract has exactly the
///     fields that step takes. A field it does not take lands in <see cref="Extra" /> and refuses the step.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "op")]
[JsonDerivedType(typeof(CopyStructureStepArg), "copyStructure")]
[JsonDerivedType(typeof(MoveGridStepArg), "moveGrid")]
[JsonDerivedType(typeof(AddMeasuresStepArg), "addMeasures")]
[JsonDerivedType(typeof(SetTempoStepArg), "setTempo")]
[JsonDerivedType(typeof(AddSilenceStepArg), "addSilence")]
[JsonDerivedType(typeof(CreateLinkStepArg), "createLink")]
[JsonDerivedType(typeof(LinkAllStepArg), "linkAll")]
[JsonDerivedType(typeof(AddLinkPlacementStepArg), "addLinkPlacement")]
[JsonDerivedType(typeof(UnlinkStepArg), "unlink")]
[JsonDerivedType(typeof(SplitLinkGroupStepArg), "splitLinkGroup")]
[JsonDerivedType(typeof(RenameLinkGroupStepArg), "renameLinkGroup")]
[JsonDerivedType(typeof(CopyEditsStepArg), "copyEdits")]
[JsonDerivedType(typeof(FixChartStepArg), "fixChart")]
[JsonDerivedType(typeof(ExportFixStepArg), "exportFix")]
[JsonDerivedType(typeof(GenerateHandShapesStepArg), "generateHandShapes")]
[JsonDerivedType(typeof(GenerateFhpStepArg), "generateFhp")]
[JsonDerivedType(typeof(GenerateLevelsStepArg), "generateLevels")]
[JsonDerivedType(typeof(PowerChordStepArg), "powerChord")]
[JsonDerivedType(typeof(MergeIntoChordsStepArg), "mergeIntoChords")]
[JsonDerivedType(typeof(SplitChordsStepArg), "splitChords")]
[JsonDerivedType(typeof(MutedStrumsToChordsStepArg), "mutedStrumsToChords")]
[JsonDerivedType(typeof(RemoveDoubleStopNamesStepArg), "removeDoubleStopNames")]
[JsonDerivedType(typeof(FixFindingStepArg), "fixFinding")]
[JsonDerivedType(typeof(GenerateFingeringsStepArg), "generateFingerings")]
[JsonDerivedType(typeof(GenerateFhpRangeStepArg), "generateFhpRange")]
[JsonDerivedType(typeof(DlcBuilderFixesStepArg), "dlcBuilderFixes")]
[JsonDerivedType(typeof(PairFingeringStepArg), "pairFingering")]
[JsonDerivedType(typeof(ChordFlagStepArg), "chordFlag")]
[JsonDerivedType(typeof(GhostGemsStepArg), "ghostGems")]
[JsonDerivedType(typeof(TappedHarmonicStepArg), "tappedHarmonic")]
[JsonDerivedType(typeof(GenerateArpeggioStepArg), "generateArpeggio")]
[JsonDerivedType(typeof(AcceptSuggestedArpeggiosStepArg), "acceptSuggestedArpeggios")]
[JsonDerivedType(typeof(SetToneChangeToneStepArg), "setToneChangeTone")]
[JsonDerivedType(typeof(AddToneChangeStepArg), "addToneChange")]
[JsonDerivedType(typeof(MoveToneChangeStepArg), "moveToneChange")]
[JsonDerivedType(typeof(RemoveToneChangeStepArg), "removeToneChange")]
[JsonDerivedType(typeof(SetChordFretsStepArg), "setChordFrets")]
[JsonDerivedType(typeof(RepeatPreviousChordStepArg), "repeatPreviousChord")]
[JsonDerivedType(typeof(AddChordTemplateStepArg), "addChordTemplate")]
[JsonDerivedType(typeof(EditChordTemplateStepArg), "editChordTemplate")]
[JsonDerivedType(typeof(AddEventStepArg), "addEvent")]
[JsonDerivedType(typeof(EditEventStepArg), "editEvent")]
[JsonDerivedType(typeof(MoveEventStepArg), "moveEvent")]
[JsonDerivedType(typeof(RemoveEventStepArg), "removeEvent")]
[JsonDerivedType(typeof(NotesStepArg), "notes")]
[JsonDerivedType(typeof(SetHandShapeSpanStepArg), "setHandShapeSpan")]
[JsonDerivedType(typeof(SplitHandShapeStepArg), "splitHandShape")]
[JsonDerivedType(typeof(MergeHandShapesStepArg), "mergeHandShapes")]
[JsonDerivedType(typeof(RemoveHandShapeStepArg), "removeHandShape")]
[JsonDerivedType(typeof(GenerateGripStepArg), "generateGrip")]
[JsonDerivedType(typeof(ArpeggioToGripStepArg), "arpeggioToGrip")]
[JsonDerivedType(typeof(GenerateShowlightsStepArg), "generateShowlights")]
[JsonDerivedType(typeof(AddShowlightStepArg), "addShowlight")]
[JsonDerivedType(typeof(MoveShowlightStepArg), "moveShowlight")]
[JsonDerivedType(typeof(RemoveShowlightStepArg), "removeShowlight")]
[JsonDerivedType(typeof(SetAudioCheckSpotsStepArg), "setAudioCheckSpots")]
[JsonDerivedType(typeof(SetSongMetadataStepArg), "setSongMetadata")]
[JsonDerivedType(typeof(MoveBeatStepArg), "moveBeat")]
[JsonDerivedType(typeof(SetBeatStepArg), "setBeat")]
[JsonDerivedType(typeof(TempoRampStepArg), "tempoRamp")]
[JsonDerivedType(typeof(FermataStepArg), "fermata")]
[JsonDerivedType(typeof(AnchorMeasuresStepArg), "anchorMeasures")]
[JsonDerivedType(typeof(ClearAnchorsStepArg), "clearAnchors")]
[JsonDerivedType(typeof(InsertBeatStepArg), "insertBeat")]
[JsonDerivedType(typeof(RemoveBeatStepArg), "removeBeat")]
[JsonDerivedType(typeof(InsertMeasuresStepArg), "insertMeasures")]
[JsonDerivedType(typeof(RemoveMeasuresStepArg), "removeMeasures")]
[JsonDerivedType(typeof(SquashLevelsStepArg), "squashLevels")]
[JsonDerivedType(typeof(CopyLevelStepArg), "copyLevel")]
[JsonDerivedType(typeof(ApplyChordTemplateStepArg), "applyChordTemplate")]
[JsonDerivedType(typeof(MergeChordTemplateStepArg), "mergeChordTemplate")]
[JsonDerivedType(typeof(RemoveUnusedChordTemplatesStepArg), "removeUnusedChordTemplates")]
[JsonDerivedType(typeof(RefretStepArg), "refret")]
[JsonDerivedType(typeof(DoubleTimeStepArg), "doubleTime")]
[JsonDerivedType(typeof(HalfTimeStepArg), "halfTime")]
[JsonDerivedType(typeof(HandShapesFromLetRingStepArg), "handShapesFromLetRing")]
[JsonDerivedType(typeof(ShiftNotesStepArg), "shiftNotes")]
[JsonDerivedType(typeof(NoteTechniqueStepArg), "noteTechnique")]
[JsonDerivedType(typeof(NudgeNotesStepArg), "nudgeNotes")]
[JsonDerivedType(typeof(PasteRangeStepArg), "pasteRange")]
[JsonDerivedType(typeof(ApplyHandShapeTemplateStepArg), "applyHandShapeTemplate")]
[JsonDerivedType(typeof(AcceptSuggestedHandShapesStepArg), "acceptSuggestedHandShapes")]
[JsonDerivedType(typeof(NameChordsStepArg), "nameChords")]
[JsonDerivedType(typeof(CaptureRiffStepArg), "captureRiff")]
[JsonDerivedType(typeof(PasteRiffStepArg), "pasteRiff")]
[JsonDerivedType(typeof(RenameRiffStepArg), "renameRiff")]
[JsonDerivedType(typeof(DeleteRiffStepArg), "deleteRiff")]
[JsonDerivedType(typeof(AddAnnotationStepArg), "addAnnotation")]
[JsonDerivedType(typeof(EditAnnotationStepArg), "editAnnotation")]
[JsonDerivedType(typeof(ResolveAnnotationStepArg), "resolveAnnotation")]
[JsonDerivedType(typeof(DeleteAnnotationStepArg), "deleteAnnotation")]
[JsonDerivedType(typeof(SetBookmarkStepArg), "setBookmark")]
[JsonDerivedType(typeof(ClearBookmarkStepArg), "clearBookmark")]
[JsonDerivedType(typeof(IgnoreFindingStepArg), "ignoreFinding")]
[JsonDerivedType(typeof(UnignoreFindingStepArg), "unignoreFinding")]
[JsonDerivedType(typeof(SetArrangementSettingsStepArg), "setArrangementSettings")]
[JsonDerivedType(typeof(AddArrangementStepArg), "addArrangement")]
[JsonDerivedType(typeof(ConvertArrangementTuningStepArg), "convertArrangementTuning")]
[JsonDerivedType(typeof(DeleteArrangementStepArg), "deleteArrangement")]
[JsonDerivedType(typeof(PropagatePhraseStepArg), "propagatePhrase")]
[JsonDerivedType(typeof(StampSectionStepArg), "stampSection")]
[JsonDerivedType(typeof(RenameSectionStepArg), "renameSection")]
[JsonDerivedType(typeof(DeleteSectionStepArg), "deleteSection")]
[JsonDerivedType(typeof(AlignBeatGridStepArg), "alignBeatGrid")]
[JsonDerivedType(typeof(ApplyBpmEstimateStepArg), "applyBpmEstimate")]
[JsonDerivedType(typeof(AlignToRecordingStepArg), "alignToRecording")]
[JsonDerivedType(typeof(LockBeatMapStepArg), "lockBeatMap")]
[JsonDerivedType(typeof(SetDefaultStartSilenceStepArg), "setDefaultStartSilence")]
[JsonDerivedType(typeof(DeleteChordTemplateStepArg), "deleteChordTemplate")]
[JsonDerivedType(typeof(SplitChordTemplateStepArg), "splitChordTemplate")]
[JsonDerivedType(typeof(SetChordTemplatePinnedStepArg), "setChordTemplatePinned")]
[JsonDerivedType(typeof(ApplySuggestedChordNameStepArg), "applySuggestedChordName")]
[JsonDerivedType(typeof(ApplyContainingShapeStepArg), "applyContainingShape")]
[JsonDerivedType(typeof(AddLyricStepArg), "addLyric")]
[JsonDerivedType(typeof(MoveLyricStepArg), "moveLyric")]
[JsonDerivedType(typeof(ResizeLyricStepArg), "resizeLyric")]
[JsonDerivedType(typeof(SetLyricTextStepArg), "setLyricText")]
[JsonDerivedType(typeof(MarkLyricReviewedStepArg), "markLyricReviewed")]
[JsonDerivedType(typeof(SetLyricPhraseEndStepArg), "setLyricPhraseEnd")]
[JsonDerivedType(typeof(SetLyricWordPartStepArg), "setLyricWordPart")]
[JsonDerivedType(typeof(CloseLyricGapsStepArg), "closeLyricGaps")]
[JsonDerivedType(typeof(AddVocalTrackStepArg), "addVocalTrack")]
[JsonDerivedType(typeof(RemoveVocalTrackStepArg), "removeVocalTrack")]
[JsonDerivedType(typeof(SetVocalTrackStyleStepArg), "setVocalTrackStyle")]
[JsonDerivedType(typeof(SetVocalPhrasesStepArg), "setVocalPhrases")]
[JsonDerivedType(typeof(SlideInToSlideStepArg), "slideInToSlide")]
[JsonDerivedType(typeof(SetSynthPlayStyleStepArg), "setSynthPlayStyle")]
[JsonDerivedType(typeof(ImportRsXmlStepArg), "importRsXml")]
[JsonDerivedType(typeof(SetPackageMetadataStepArg), "setPackageMetadata")]
[JsonDerivedType(typeof(ImportGuitarProStepArg), "importGuitarPro")]
[JsonDerivedType(typeof(ImportMidiStepArg), "importMidi")]
[JsonDerivedType(typeof(AttachAudioStepArg), "attachAudio")]
[JsonDerivedType(typeof(AttachYoutubeAudioStepArg), "attachYoutubeAudio")]
[JsonDerivedType(typeof(SeparateStemsStepArg), "separateStems")]
[JsonDerivedType(typeof(AttachTabStepArg), "attachTab")]
[JsonDerivedType(typeof(AddPhraseStepArg), "addPhrase")]
[JsonDerivedType(typeof(RemovePhraseStepArg), "removePhrase")]
[JsonDerivedType(typeof(AddSectionStepArg), "addSection")]
[JsonDerivedType(typeof(RemoveSectionStepArg), "removeSection")]
[JsonDerivedType(typeof(SetAnchorStepArg), "setAnchor")]
[JsonDerivedType(typeof(MoveAnchorStepArg), "moveAnchor")]
[JsonDerivedType(typeof(RemoveAnchorStepArg), "removeAnchor")]
[JsonDerivedType(typeof(SetAnchorWidthStepArg), "setAnchorWidth")]
[JsonDerivedType(typeof(SetArrangementTonesStepArg), "setArrangementTones")]
[JsonDerivedType(typeof(ReplaceToneInArrangementStepArg), "replaceToneInArrangement")]
[JsonDerivedType(typeof(UnlinkAllStepArg), "unlinkAll")]
[JsonDerivedType(typeof(FixAllStepArg), "fixAll")]
[JsonDerivedType(typeof(SetStructureStepArg), "setStructure")]
[JsonDerivedType(typeof(SuggestAnchorsStepArg), "suggestAnchors")]
[JsonDerivedType(typeof(CopyToNearRepeatsStepArg), "copyToNearRepeats")]
internal abstract record ChartStepArg
{
    /// <summary>The step this contract is.</summary>
    [JsonIgnore]
    public OperationStepOp Op => McpStepCatalog.OpOf(GetType());

    /// <summary>Fields the client sent that this step does not take.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }

    /// <summary>Refuses the step when the client sent a field it does not take.</summary>
    public void Check()
    {
        if (Extra?.Any(f => f.Value.ValueKind != JsonValueKind.Null || !McpStepCatalog.WireFields.Contains(f.Key)) == true)
            throw new McpToolException($"step {Op} takes only {string.Join(", ", McpStepCatalog.Of(Op).Fields)}");
    }

    /// <summary>This step's planner: the registry step it becomes on <paramref name="c" />'s grid.</summary>
    public abstract ChartOperationStep Plan(McpStepContext c);
}

/// <summary>
///     A step that may name chord templates by frets in place of ids; each field defaults to none, and a contract that
///     takes it implements it with its own field.
/// </summary>
internal interface ITemplateFretsArg
{
    /// <summary>The frets that stand for <c>templateId</c>.</summary>
    string? TemplateFrets => null;

    /// <summary>The frets that stand for <c>onlyFromTemplateId</c>.</summary>
    string? OnlyFromTemplateFrets => null;

    /// <summary>The frets that stand for <c>fromTemplateId</c>.</summary>
    string? FromTemplateFrets => null;

    /// <summary>The frets that stand for <c>intoTemplateId</c>.</summary>
    string? IntoTemplateFrets => null;
}
