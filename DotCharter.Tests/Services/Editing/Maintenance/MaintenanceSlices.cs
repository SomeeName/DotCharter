using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.FretAnchors;
using DotCharter.Services.Editing.Fixing;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Phrases;
using DotCharter.Services.Editing.Refret;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Services.Editing.Maintenance;

/// <summary>Builds each chart maintenance service on its own over the power-tools harness's chart, history and
/// editor, so a slice's tests run without the other five.</summary>
internal static class MaintenanceSlices
{
    public static TempoMapMaintenance TempoMap(ChartPowerToolsTests.Harness h) =>
        new(h.Editor, new FakeConfigurationService(), h.History, new FakeAppLogger(), h.Session, h.State, FakeLocalization.English());

    public static ChartGenerationMaintenance Generation(ChartPowerToolsTests.Harness h) =>
        new(h.Editor, new ChartImprovementService(), new FakeConfigurationService(), new FretAnchorGenerationService(), h.History,
            new LevelSquashService(), new FakeAppLogger(), TestChordNaming.Policy, h.State,
            new ArrangementAutoFixService(TestChordNaming.Policy));

    public static PowerToolMaintenance PowerTools(ChartPowerToolsTests.Harness h)
    {
        var logger = new FakeAppLogger();
        return new(h.Editor, h.History, new LevelGenerationService(FixedChordNamingPolicy.Default), logger,
            new PhraseIterationPropagationService(h.History, new EditingScope(h.State), logger), h.State,
            new RefretService(new FretAnchorGenerationService(), new FingeringGenerationService()), FakeLocalization.English());
    }

    public static ExportFixMaintenance ExportFixes(ChartPowerToolsTests.Harness h) =>
        new(h.Editor, new FakeConfigurationService(), new FretAnchorGenerationService(), h.History, new FakeAppLogger(), h.State,
            new ArrangementAutoFixService(TestChordNaming.Policy), FakeLocalization.English());

    public static ChordEditingMaintenance ChordEditing(ChartPowerToolsTests.Harness h) =>
        new(h.Editor, new FakeConfigurationService(), h.History, new FakeAppLogger(), TestChordNaming.Policy, h.State);

    public static StructureMaintenance Structure(ChartPowerToolsTests.Harness h) =>
        new(h.Editor, new FakeConfigurationService(), h.History, new LevelGenerationService(FixedChordNamingPolicy.Default), new FakeAppLogger(), h.State,
            FixedChordNamingPolicy.Default);
}
