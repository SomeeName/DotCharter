// The hotspot list: every member over the complexity budget when it landed (#837).
namespace DotCharter.Tests.Infrastructure;

public sealed partial class MethodComplexityBudgetTests
{
    // Measured 2026-10-15 (#837), lines re-measured as code lines 2026-12-13 (#1795):
    // (member, cyclomatic ceiling, line ceiling). A metric
    // inside the budget is written AT the budget. Rows only ever get deleted or lowered.
    private static readonly Hotspot[] Hotspots =
    [
        new("DotCharter.Core/Domain/Validation/ArrangementIssueType.cs::ArrangementIssueTypeExtensions.GetCode(1)", 58, 120),
        new("DotCharter.Core/Domain/Validation/ArrangementIssueType.cs::ArrangementIssueTypeExtensions.GetSeverity(1)", 34, 120),
        new("DotCharter.Core/Fretboard/TuningUtilities.cs::TuningUtilities.TryGetOffsetsForTuningType(3)", 39, 120),
        new("DotCharter.Presentation/Shared/Library/LibraryQuery.cs::LibraryQuery.Matches(3)", 30, 120),
        new("DotCharter.Services/Ai/Match/RigSampler.Knobs.cs::RigSampler.SampleRaw(5)", 48, 120),
        new("DotCharter.Services/Ai/Match/RigSampler.cs::RigSampler.Sample(2)", 39, 120),
        new("DotCharter.Services/Ai/Match/Search/CmaEs.cs::CmaEs.MinimizeAsync(4)", 28, 149),
        new("DotCharter.Services/Audio/Coordination/AudioPlaybackCoordinator.cs::AudioPlaybackCoordinator.ScheduleClicks(1)", 26, 120),
        new("DotCharter.Services/Editing/Catalog/PhrasePasteCompatibility.cs::PhrasePasteCompatibility.Evaluate(3)", 29, 120),
        new("DotCharter.Services/Editing/Refret/RefretPlanner.cs::RefretPlanner.BuildStringCouplings(1)", 32, 120),
        new("DotCharter.Services/Editing/Selection/Patterns/MatchPatternCatalog.cs::MatchPatternCatalog.BuiltIns(0)", 25, 123),
        new("DotCharter.Services/Editing/Selection/Patterns/PatternSummary.cs::PatternSummary.Describe(2)", 26, 120),
        new("DotCharter.Services/Editing/Tempo/TempoMapBeats.cs::TempoMapBeats.RemoveContentAtBeat(2)", 30, 120),
        new("DotCharter.Services/Export/Package/RsManifestGenerator.cs::RsManifestGenerator.GetSectionUiName(1)", 33, 120),
        new("DotCharter.Services/Export/Package/RsTechniques.cs::RsTechniques.GetTechniques(2)", 49, 120),
        new("DotCharter.Services/Export/Sheet/AlphaTexExporter.cs::AlphaTexExporter.EmitMeasure(8)", 32, 120),
        new("DotCharter.Services/Export/Sng/SngFromDomainMapper.cs::SngFromDomainMapper.ConvertEntity(12)", 25, 159),
        new("DotCharter.Services/Library/Cache/DeviceRateWavHeader.cs::DeviceRateWavHeader.Read(1)#2", 34, 120),
        new("DotCharter.Services/Parsing/Eof/EofExporter.cs::EofExportSession.WriteProGuitarSections(1)", 27, 120),
        new("DotCharter.Services/Update/GitHubUpdateService.cs::GitHubUpdateService.TryDownloadPartialAsync(4)", 25, 125),
        new("DotCharter.Tone.UI/Controls/Fire/FireKnob.cs::FireKnob.OnPropertyChanged(1)", 41, 120),
        new("DotCharter.Tone.UI/ViewModels/PlayMode/PedalboardViewModel.Node.cs::PedalNodeViewModel..ctor(8)", 40, 146),
        new("DotCharter.Tone/Audio/ChartSynth/ChartNoteEventBuilder.cs::ChartNoteEventBuilder.ReleaseFor(6)", 36, 120),
        new("DotCharter.Tone/Audio/Dsp/Presets/DspTonePresetLibrary.Captures.cs::DspTonePresetLibrary.BuildCaptureBacked(0)", 25, 472),
        new("DotCharter.Tone/Audio/Dsp/Presets/DspTonePresetLibrary.cs::DspTonePresetLibrary.Build(0)", 25, 653),
        new("DotCharter.Tone/Audio/Dsp/RsToneConversion/DcRigApplier.cs::DcRigApplier.ApplyLocked(1)", 47, 164),
        new("DotCharter.Tone/Audio/Dsp/RsToneConversion/DcRigLoudnessNormalizer.cs::DcRigLoudnessNormalizer.EstimateChainOutputDb(2)", 44, 175),
        new("DotCharter.Tone/Audio/Dsp/RsToneConversion/RsDriveMapper.cs::RsDriveMapper.BuildBassOd(4)", 29, 120),
        new("DotCharter.Tone/Audio/Dsp/RsToneConversion/RsTimeEffectMapper.cs::RsTimeEffectMapper.BuildDelay(4)", 32, 120),
        new("DotCharter.Tone/Audio/Dsp/RsToneConversion/RsDriveMapper.cs::RsDriveMapper.BuildDistortion(4)", 26, 120),
        new("DotCharter.Tone/Audio/Dsp/RsToneConversion/RsDynamicsMapper.cs::RsDynamicsMapper.BuildDynamics(4)", 42, 120),
        new("DotCharter.Tone/Audio/Dsp/RsToneConversion/RsModulationMapper.cs::RsModulationMapper.BuildModulation(4)", 30, 120),
        new("DotCharter.UI/App.ViewModelServices.cs::AppViewModelServices.AddViewModelServices(1)", 25, 125),
        new("DotCharter.UI/Controls/ChordBoxControl.cs::ChordBoxControl.Render(1)", 38, 120),
        new("DotCharter.UI/Controls/Markdown/MarkdownParser.cs::MarkdownParser.ParseInto(6)", 35, 120),
        new("DotCharter.UI/Controls/Sheet/SheetMusicView.cs::SheetMusicView.UpdateSelectionHighlights(0)", 26, 120),
        new("DotCharter.UI/Input/AppKeybindRegistrar.cs::AppKeybindRegistrar.RegisterAll(0)", 25, 271),
        new("DotCharter.UI/ViewModels/CommandPalette/CommandCatalog.cs::CommandCatalog.Build(2)", 25, 310),
        new("DotCharter.UI/ViewModels/Editor/Inspector/InspectorIssueFieldMap.cs::InspectorIssueFieldMap.Map(1)", 56, 120),
        new("DotCharter.UI/ViewModels/Panels/BendEditorViewModel.cs::BendEditorViewModel.DetectPreset(1)", 26, 120),
        new("DotCharter.Services/Editing/ChordShapes/ChordTemplateFingeringBackfill.cs::ChordTemplateFingeringBackfill.Plan(6)", 27, 120),
        new("DotCharter.UI/ViewModels/Panels/LibraryScreen.cs::LibraryScreen.OnBrowserChanged(2)", 27, 120),
        new("DotCharter.UI/ViewModels/Shell/MainWindowViewModel.cs::MainWindowViewModel..ctor(35)", 25, 158),
        new("DotCharter.UI/ViewModels/Shell/StemSeparationViewModel.cs::StemSeparationViewModel.SeparateStemsCoreAsync(2)", 25, 132),
        new("DotCharter.UI/Views/MainWindow.Input.cs::MainWindow.GlobalKeyDownPreview(2)", 55, 120),
        new("DotCharter.UI/Views/MainWindow.axaml.cs::MainWindow..ctor(0)", 29, 173),
        new("DotCharter.UI/Views/Shell/MainWindowDiagnostics.cs::MainWindowDiagnostics.ArmPerfAutopilot(0)", 31, 120),
    ];
}
