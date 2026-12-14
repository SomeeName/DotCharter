namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     The helpers that took their parent when <see cref="ParentPassingLintTests" /> landed (#1795), each with the
///     reason it stays for now. Shrink-only: a row goes when its helper gets its own data or interface; never add one.
/// </summary>
internal static class ParentPassingPins
{
    public static readonly Dictionary<string, string> Pinned = new(StringComparer.Ordinal)
    {
        ["DotCharter.Presentation/Screens/Dialogs/InlineEditViewModel.cs::InlineEditViewModel <- SectionQuickAddViewModel"] =
            "existing when the lint landed: gets SectionQuickAddViewModel through its constructor; reads 3 of its members",
        ["DotCharter.Presentation/Screens/Dialogs/RocksmithExportContinuation.cs::RocksmithExportContinuation <- RocksmithExportViewModel"] =
            "existing when the lint landed: RocksmithExportViewModel creates it with `this`; reads 5 of its members",
        ["DotCharter.Presentation/Screens/Dialogs/RocksmithExportSupport.cs::RocksmithExportSupport <- RocksmithExportViewModel"] =
            "existing when the lint landed: RocksmithExportViewModel creates it with `this`; reads 17 of its members",
        ["DotCharter.Presentation/Screens/Settings/AudioSettingsTracking.cs::AudioSettingsTracking <- AudioSettingsViewModel"] =
            "existing when the lint landed: AudioSettingsViewModel creates it with `this`; reads 12 of its members",
        ["DotCharter.Presentation/Screens/Settings/DropTunerCaptions.cs::DropTunerCaptions <- AudioSettingsViewModel"] =
            "existing when the lint landed: AudioSettingsViewModel creates it with `this`; reads 3 of its members",
        ["DotCharter.Presentation/Screens/Settings/UpdatesSettingsViewModel.cs::UpdatesSettingsViewModel <- GitHubSignInViewModel"] =
            "existing when the lint landed: gets GitHubSignInViewModel through its constructor; reads 5 of its members",
        ["DotCharter.RigLab/AiSettingsViewModel.cs::AiSettingsViewModel <- RigLabConfigService"] =
            "existing when the lint landed: gets RigLabConfigService through its constructor; reads 5 of its members",
        ["DotCharter.RigLab/RigLabHost.cs::RigLabHost <- RigLabConfigService"] =
            "existing when the lint landed: gets RigLabConfigService through its constructor; reads 5 of its members",
        ["DotCharter.RigLab/VstRackViewModel.cs::VstRackViewModel <- VstChainSlotViewModel"] =
            "existing when the lint landed: a static helper over VstChainSlotViewModel (Entry); reads 4 of its members",
        ["DotCharter.Tone.UI/Controls/Fire/RigFaceplateView.cs::RigFaceplateView <- PedalParamViewModel"] =
            "existing when the lint landed: a static helper over PedalParamViewModel (CreateWindow); reads 4 of its members",
        ["DotCharter.Tone.UI/ViewModels/PlayMode/AmpFxRigViewModel.cs::AmpFxRigViewModel <- PedalboardViewModel"] =
            "existing when the lint landed: gets PedalboardViewModel through its constructor; reads 26 of its members",
        ["DotCharter.Tone.UI/ViewModels/PlayMode/PedalModelSelectorViewModel.cs::PedalModelSelectorViewModel <- PedalParamViewModel"] =
            "existing when the lint landed: gets PedalParamViewModel through its constructor; reads 6 of its members",
        ["DotCharter.Tone.UI/ViewModels/PlayMode/PedalboardViewModel.Params.cs::PedalTransportStateViewModel <- PedalTransportParamViewModel"] =
            "existing when the lint landed: PedalTransportParamViewModel creates it with `this`; reads 2 of its members",
        ["DotCharter.Tone.UI/ViewModels/PlayMode/RigCaptureRow.cs::RigCaptureRow <- PedalStringParamViewModel"] =
            "existing when the lint landed: gets PedalStringParamViewModel through its constructor; reads 3 of its members",
        ["DotCharter.Tone.UI/ViewModels/PlayMode/RigControlAssignmentEditorViewModel.cs::RigControlAssignmentEditorViewModel <- RigMacroBankViewModel"] =
            "existing when the lint landed: RigMacroBankViewModel creates it with `this`; reads 4 of its members",
        ["DotCharter.Tone.UI/ViewModels/PlayMode/RigDockUnit.cs::RigDockUnit <- PedalNodeViewModel"] =
            "existing when the lint landed: gets PedalNodeViewModel through its constructor; reads 23 of its members",
        ["DotCharter.Tone.UI/ViewModels/PlayMode/RigDockUnit.cs::RigDockUnit <- PedalboardViewModel"] =
            "existing when the lint landed: gets PedalboardViewModel through its constructor; reads 4 of its members",
        ["DotCharter.Tone.UI/ViewModels/PlayMode/RigGearCatalog.cs::RigGearCatalog <- GearRailViewModel"] =
            "existing when the lint landed: gets GearRailViewModel through its constructor; reads 4 of its members",
        ["DotCharter.Tone.UI/ViewModels/PlayMode/RigGearRows.cs::RigGearItem <- GearCardViewModel"] =
            "existing when the lint landed: gets GearCardViewModel through its constructor; reads 4 of its members",
        ["DotCharter.Tone.UI/ViewModels/PlayMode/RigMacroBankViewModel.cs::RigMacroBankViewModel <- PedalboardViewModel"] =
            "existing when the lint landed: PedalboardViewModel creates it with `this`; reads 4 of its members",
        ["DotCharter.Tone.UI/ViewModels/PlayMode/RigMacroBankViewModel.cs::RigMacroViewModel <- RigMacroBankViewModel"] =
            "existing when the lint landed: RigMacroBankViewModel creates it with `this`; reads 1 of its members",
        ["DotCharter.Tone.UI/ViewModels/PlayMode/RigMicPlacementViewModel.cs::RigMicChoice <- RigMicPlacementViewModel"] =
            "existing when the lint landed: RigMicPlacementViewModel creates it with `this`; reads 1 of its members",
        ["DotCharter.Tone.UI/ViewModels/PlayMode/RigMicPlacementViewModel.cs::RigMicPlacementViewModel <- PedalParamViewModel"] =
            "existing when the lint landed: gets PedalParamViewModel through its constructor; reads 4 of its members",
        ["DotCharter.Tone.UI/ViewModels/PlayMode/RigRoutingConsoleViewModel.cs::RigRoutingConsoleViewModel <- PedalboardViewModel"] =
            "existing when the lint landed: gets PedalboardViewModel through its constructor; reads 9 of its members",
        ["DotCharter.Tone.UI/ViewModels/PlayMode/RigSceneSlotViewModel.cs::RigSceneSlotViewModel <- PedalboardViewModel"] =
            "existing when the lint landed: PedalboardViewModel creates it with `this`; reads 5 of its members",
        ["DotCharter.Tone.UI/ViewModels/PlayMode/RigSetlistsViewModel.cs::RigSetlistEntryViewModel <- RigSetlistsViewModel"] =
            "existing when the lint landed: RigSetlistsViewModel creates it with `this`; reads 4 of its members",
        ["DotCharter.Tone.UI/ViewModels/PlayMode/RigSetlistsViewModel.cs::RigSetlistViewModel <- RigSetlistsViewModel"] =
            "existing when the lint landed: RigSetlistsViewModel creates it with `this`; reads 2 of its members",
        ["DotCharter.Tone.UI/Views/PlayMode/RigToneCardContextMenu.cs::RigToneCardContextMenu <- PresetBrowserViewModel"] =
            "existing when the lint landed: a static helper over PresetBrowserViewModel (Build); reads 7 of its members",
        ["DotCharter.Tone.UI/Views/PlayMode/RigUnitContextMenu.cs::RigUnitContextMenu <- PedalboardViewModel"] =
            "existing when the lint landed: a static helper over PedalboardViewModel (Build); reads 13 of its members",
        ["DotCharter.UI.Gallery/GalleryViewModel.cs::GalleryPageItem <- GalleryViewModel"] =
            "existing when the lint landed: GalleryViewModel creates it with `this`; reads 2 of its members",
        ["DotCharter.UI.Gallery/GalleryViewModel.cs::GalleryVariantItem <- GalleryViewModel"] =
            "existing when the lint landed: GalleryViewModel creates it with `this`; reads 2 of its members",
        ["DotCharter.UI/Controls/ColumnFlowBendPlot.cs::ColumnFlowBendPlot <- BendEditorViewModel"] =
            "existing when the lint landed: a static helper over BendEditorViewModel (Press); reads 5 of its members",
        ["DotCharter.UI/Editing/Tracks/RibbonLaneRules.cs::RibbonTrackContent <- ChartEditorViewModel"] =
            "existing when the lint landed: a static helper over ChartEditorViewModel (Of); reads 4 of its members",
        ["DotCharter.UI/Input/AppKeybindRegistrar.cs::AppKeybindRegistrar <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 15 of its members",
        ["DotCharter.UI/Input/AppKeybindRegistrar.cs::AppKeybindRegistrar <- InspectorViewModel"] =
            "existing when the lint landed: gets InspectorViewModel through its constructor; reads 4 of its members",
        ["DotCharter.UI/Input/AppKeybindRegistrar.cs::AppKeybindRegistrar <- LyricsInspectorViewModel"] =
            "existing when the lint landed: gets LyricsInspectorViewModel through its constructor; reads 3 of its members",
        ["DotCharter.UI/Input/AppKeybindRegistrar.cs::AppKeybindRegistrar <- MainWindowViewModel"] =
            "existing when the lint landed: gets MainWindowViewModel through its constructor; reads 22 of its members",
        ["DotCharter.UI/Input/AppKeybindRegistrar.cs::AppKeybindRegistrar <- TransportViewModel"] =
            "existing when the lint landed: gets TransportViewModel through its constructor; reads 11 of its members",
        ["DotCharter.UI/Layout/SideInspectorLayout.cs::SideInspectorLayout <- MainWindowViewModel"] =
            "existing when the lint landed: gets MainWindowViewModel through its constructor; reads 7 of its members",
        ["DotCharter.UI/ViewModels/CommandPalette/CommandCatalog.cs::CommandCatalog <- MainWindowViewModel"] =
            "existing when the lint landed: MainWindowViewModel creates it with `this`; reads 67 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/ChartProposalsViewModel.cs::ChartProposalsViewModel <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 4 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/ChartSoundRoutingViewModel.cs::ChartSoundRoutingViewModel <- TransportViewModel"] =
            "existing when the lint landed: TransportViewModel creates it with `this`; reads 7 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/ChordLibraryViewModel.cs::ChordLibraryViewModel <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 6 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/ChordLibraryViewModel.cs::ChordLibraryViewModel <- ChordTemplateEditorViewModel"] =
            "existing when the lint landed: gets ChordTemplateEditorViewModel through its constructor; reads 4 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/EqModuleViewModel.cs::EqBandChipViewModel <- EqModuleViewModel"] =
            "existing when the lint landed: EqModuleViewModel creates it with `this`; reads 6 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/EqModuleViewModel.cs::EqTypeOptionViewModel <- EqModuleViewModel"] =
            "existing when the lint landed: EqModuleViewModel creates it with `this`; reads 2 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/ExportReadinessViewModel.cs::ExportReadinessViewModel <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 4 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/GripInspectorViewModel.cs::GripInspectorViewModel <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 4 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/GripRow.cs::GripRow <- GripInspectorViewModel"] =
            "existing when the lint landed: GripInspectorViewModel creates it with `this`; reads 7 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/HandShapeEditorViewModel.cs::HandShapeEditorViewModel <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 5 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/InspectorIssuesViewModel.cs::InspectorIssuesViewModel <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 6 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/InspectorIssuesViewModel.cs::InspectorIssuesViewModel <- ExportReadinessViewModel"] =
            "existing when the lint landed: gets ExportReadinessViewModel through its constructor; reads 3 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/InspectorSoundSource.cs::InspectorSoundSource <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 4 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/InspectorSoundSource.cs::InspectorSoundSource <- GripInspectorViewModel"] =
            "existing when the lint landed: gets GripInspectorViewModel through its constructor; reads 12 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/InspectorSoundSource.cs::InspectorSoundSource <- SoundQueueViewModel"] =
            "existing when the lint landed: gets SoundQueueViewModel through its constructor; reads 4 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/InspectorStagedEdits.cs::InspectorStagedEdits <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 7 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/IssuesSectionsViewModel.cs::IssuesSectionsViewModel <- ExportReadinessViewModel"] =
            "existing when the lint landed: gets ExportReadinessViewModel through its constructor; reads 3 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/IssuesV3ViewModel.cs::IssuesV3ViewModel <- ExportReadinessViewModel"] =
            "existing when the lint landed: gets ExportReadinessViewModel through its constructor; reads 3 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/IssuesV3ViewModel.cs::IssuesV3ViewModel <- InspectorIssuesViewModel"] =
            "existing when the lint landed: InspectorIssuesViewModel creates it with `this`; reads 8 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/LyricsV3ViewModel.cs::LyricsV3ViewModel <- LyricsInspectorViewModel"] =
            "existing when the lint landed: gets LyricsInspectorViewModel through its constructor; reads 5 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/MixerMcpBridge.cs::MixerMcpBridge <- ChartSoundRoutingViewModel"] =
            "existing when the lint landed: a static helper over ChartSoundRoutingViewModel (Routing); reads 6 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/MixerMcpBridge.cs::MixerMcpBridge <- ChartSynthInstrumentViewModel"] =
            "existing when the lint landed: a static helper over ChartSynthInstrumentViewModel (Instrument); reads 10 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/MixerMcpBridge.cs::MixerMcpBridge <- EqModuleViewModel"] =
            "existing when the lint landed: a static helper over EqModuleViewModel (Eq); reads 6 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/MixerV3Channel.cs::MixerV3Channel <- StemTrackViewModel"] =
            "existing when the lint landed: a static helper over StemTrackViewModel (Stem); reads 5 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/MixerV3ViewModel.cs::MixerV3ViewModel <- StemMixerViewModel"] =
            "existing when the lint landed: gets StemMixerViewModel through its constructor; reads 4 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/MixerV3ViewModel.cs::MixerV3ViewModel <- TransportViewModel"] =
            "existing when the lint landed: gets TransportViewModel through its constructor; reads 14 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/SelectionFindingsViewModel.cs::SelectionFindingsViewModel <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 6 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/SelectionFindingsViewModel.cs::SelectionFindingsViewModel <- SoundSectionsViewModel"] =
            "existing when the lint landed: gets SoundSectionsViewModel through its constructor; reads 4 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/SoundNextTaskViewModel.cs::SoundNextTaskViewModel <- SoundQueueViewModel"] =
            "existing when the lint landed: gets SoundQueueViewModel through its constructor; reads 5 of its members",
        ["DotCharter.UI/ViewModels/Editor/Inspector/StagedFooterViewModel.cs::StagedFooterViewModel <- SoundSectionsViewModel"] =
            "existing when the lint landed: gets SoundSectionsViewModel through its constructor; reads 3 of its members",
        ["DotCharter.UI/ViewModels/Editor/InspectorViewModel.cs::InspectorViewModel <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 7 of its members",
        ["DotCharter.UI/ViewModels/Editor/InspectorViewModel.cs::InspectorViewModel <- SoundSectionsViewModel"] =
            "existing when the lint landed: gets SoundSectionsViewModel through its constructor; reads 5 of its members",
        ["DotCharter.UI/ViewModels/Editor/InspectorViewModel.cs::InspectorViewModel <- TransportViewModel"] =
            "existing when the lint landed: gets TransportViewModel through its constructor; reads 3 of its members",
        ["DotCharter.UI/ViewModels/Editor/Linking/LinkedMeasuresViewModel.cs::LinkedMeasuresViewModel <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 6 of its members",
        ["DotCharter.UI/ViewModels/Editor/LyricSyllableList.cs::LyricSyllableList <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 5 of its members",
        ["DotCharter.UI/ViewModels/Editor/LyricsInspectorViewModel.cs::LyricsInspectorViewModel <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 8 of its members",
        ["DotCharter.UI/ViewModels/Editor/RiffPasteReadouts.cs::RiffPasteReadouts <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 3 of its members",
        ["DotCharter.UI/ViewModels/Editor/SheetMusicPaneViewModel.cs::SheetMusicPaneViewModel <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 7 of its members",
        ["DotCharter.UI/ViewModels/Editor/TransportVstRack.cs::TransportVstRack <- TransportViewModel"] =
            "existing when the lint landed: TransportViewModel creates it with `this`; reads 7 of its members",
        ["DotCharter.UI/ViewModels/Onboarding/OnboardingWizardViewModel.cs::OnboardingWizardViewModel <- AudioSettingsViewModel"] =
            "existing when the lint landed: gets AudioSettingsViewModel through its constructor; reads 21 of its members",
        ["DotCharter.UI/ViewModels/Panels/ChordApplyPreview.cs::ChordApplyPreview <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 4 of its members",
        ["DotCharter.UI/ViewModels/Panels/ChordApplyScopeController.cs::ChordApplyScopeController <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 4 of its members",
        ["DotCharter.UI/ViewModels/Panels/ChordFingeringBatch.cs::ChordFingeringBatch <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 5 of its members",
        ["DotCharter.UI/ViewModels/Panels/ChordTemplateEditPlanner.cs::ChordTemplateEditPlanner <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 9 of its members",
        ["DotCharter.UI/ViewModels/Panels/ChordTemplateEditorViewModel.cs::ChordTemplateEditorViewModel <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 7 of its members",
        ["DotCharter.UI/ViewModels/Panels/HandShapeGripGrid.cs::HandShapeGripGrid <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 4 of its members",
        ["DotCharter.UI/ViewModels/Panels/LibraryScreen.cs::LibraryScreen <- SongBrowserViewModel"] =
            "existing when the lint landed: gets SongBrowserViewModel through its constructor; reads 50 of its members",
        ["DotCharter.UI/ViewModels/Panels/LibraryScreenParts.cs::LibraryLessonsOption <- SongBrowserViewModel"] =
            "existing when the lint landed: gets SongBrowserViewModel through its constructor; reads 3 of its members",
        ["DotCharter.UI/ViewModels/PlayMode/PlayModeSettingsViewModel.cs::PlayModeSettingsViewModel <- CuratedSettingsViewModel"] =
            "existing when the lint landed: gets CuratedSettingsViewModel through its constructor; reads 3 of its members",
        ["DotCharter.UI/ViewModels/PlayMode/PlayModeSettingsViewModel.cs::PlayModeSettingsViewModel <- TransportViewModel"] =
            "existing when the lint landed: gets TransportViewModel through its constructor; reads 3 of its members",
        ["DotCharter.UI/ViewModels/PlayMode/PlayModeViewModel.cs::PlayModeViewModel <- PlayModeToneRigViewModel"] =
            "existing when the lint landed: gets PlayModeToneRigViewModel through its constructor; reads 7 of its members",
        ["DotCharter.UI/ViewModels/Shell/InspectorTabMenu.cs::InspectorTabMenu <- MainWindowViewModel"] =
            "existing when the lint landed: MainWindowViewModel creates it with `this`; reads 4 of its members",
        ["DotCharter.UI/ViewModels/Shell/MainWindowViewModel.cs::MainWindowViewModel <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 3 of its members",
        ["DotCharter.UI/ViewModels/Shell/MainWindowViewModel.cs::MainWindowViewModel <- InspectorViewModel"] =
            "existing when the lint landed: gets InspectorViewModel through its constructor; reads 3 of its members",
        ["DotCharter.UI/ViewModels/Shell/MainWindowViewModel.cs::MainWindowViewModel <- LivePlayViewModel"] =
            "existing when the lint landed: gets LivePlayViewModel through its constructor; reads 3 of its members",
        ["DotCharter.UI/ViewModels/Shell/MainWindowViewModel.cs::MainWindowViewModel <- PlayModeViewModel"] =
            "existing when the lint landed: gets PlayModeViewModel through its constructor; reads 21 of its members",
        ["DotCharter.UI/ViewModels/Shell/MainWindowViewModel.cs::MainWindowViewModel <- ShellDialogsViewModel"] =
            "existing when the lint landed: gets ShellDialogsViewModel through its constructor; reads 3 of its members",
        ["DotCharter.UI/ViewModels/Shell/MainWindowViewModel.cs::MainWindowViewModel <- StatusBarViewModel"] =
            "existing when the lint landed: gets StatusBarViewModel through its constructor; reads 8 of its members",
        ["DotCharter.UI/ViewModels/Shell/MainWindowViewModel.cs::MainWindowViewModel <- ToneRigViewModel"] =
            "existing when the lint landed: gets ToneRigViewModel through its constructor; reads 7 of its members",
        ["DotCharter.UI/ViewModels/Shell/MainWindowViewModel.cs::MainWindowViewModel <- TransportViewModel"] =
            "existing when the lint landed: gets TransportViewModel through its constructor; reads 5 of its members",
        ["DotCharter.UI/ViewModels/Shell/ProjectMenuViewModel.cs::ProjectMenuViewModel <- ImportMenuViewModel"] =
            "existing when the lint landed: gets ImportMenuViewModel through its constructor; reads 4 of its members",
        ["DotCharter.UI/ViewModels/Shell/ShellDialogsViewModel.cs::ShellDialogsViewModel <- ChartEditorViewModel"] =
            "existing when the lint landed: gets ChartEditorViewModel through its constructor; reads 5 of its members",
        ["DotCharter.UI/ViewModels/Shell/ShellDialogsViewModel.cs::ShellDialogsViewModel <- InlineEditViewModel"] =
            "existing when the lint landed: gets InlineEditViewModel through its constructor; reads 5 of its members",
        ["DotCharter.UI/ViewModels/Shell/ToneRigViewModel.cs::ToneRigViewModel <- TransportViewModel"] =
            "existing when the lint landed: gets TransportViewModel through its constructor; reads 6 of its members",
        ["DotCharter.UI/Views/Panels/BendEditorKeys.cs::BendEditorKeys <- BendEditorViewModel"] =
            "existing when the lint landed: a static helper over BendEditorViewModel (Handle); reads 5 of its members",
    };
}
