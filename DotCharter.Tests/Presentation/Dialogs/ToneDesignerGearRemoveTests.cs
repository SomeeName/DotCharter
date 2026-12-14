using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Services.Audio.Coordination;
using DotCharter.Services.Editing;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Presentation.Dialogs;

/// <summary>
///     a gear piece removed from a tone that came from a Rocksmith package (racks in slots 1 and 3, slot 2 empty)
///     stays removed, and one edit is one commit.
/// </summary>
public sealed class ToneDesignerGearRemoveTests
{
    /// <summary>A Rocksmith tone body as a package carries it: a studio EQ in rack 1, a plate reverb in rack 3.</summary>
    internal static readonly string RocksmithToneJson = (
        "{'GearList':{'Rack1':{'Type':'Racks','KnobValues':{'Rack_StudioEQ_Bass':1.5},'Key':'Rack_StudioEQ','Category':'Filter'}," +
        "'Rack3':{'Type':'Racks','KnobValues':{'Rack_StudioPlate_Time':8.5,'Rack_StudioPlate_Depth':9.5,'Rack_StudioPlate_Mix':6,'Rack_StudioPlate_Tone':34},'Key':'Rack_StudioPlate','Category':'Reverb'}," +
        "'Amp':{'Type':'Amps','KnobValues':{'Amp_MarshallDSL100H_Gain':92},'Key':'Amp_MarshallDSL100H','Category':'Amp'}," +
        "'Cabinet':{'Type':'Cabinets','KnobValues':{},'Key':'Cab_CA412C_57_Edge','Category':'Dynamic Edge'}," +
        "'PrePedal1':{'Type':'Pedals','KnobValues':{'Pedal_EQ5_63':-4},'Key':'Pedal_EQ5','Category':'Filter'}}," +
        "'ToneDescriptors':['$[35722]DISTORTION'],'NameSeparator':' - ','IsCustom':true,'Volume':'-25.000','Key':'Lead','Name':'Lead'}")
        .Replace('\'', '"');

    internal static ChartProject RocksmithToneProject()
    {
        var project = new ChartProject();
        project.ToneDefinitions.Add(new ToneDefinition { Key = "Lead", Name = "Lead", Json = RocksmithToneJson });
        project.Arrangements.Add(new Arrangement { Name = "Lead", ArrangementType = ArrangementType.Lead, ToneBase = "Lead" });
        return project;
    }

    [Fact]
    public void RemovingTheReverb_LeavesItOutOfTheProject_OneCommit()
    {
        var project = RocksmithToneProject();
        var (vm, logger, liveEdit) = Open(project);
        var slot = vm.Editor.GearSlots.Single(s => s.SelectedOption.Gear?.Key == "Rack_StudioPlate");

        vm.Editor.SelectedGearSlot = slot;
        slot.SelectedOption = slot.Options[0];

        Assert.DoesNotContain("Rack_StudioPlate", project.ToneDefinitions[0].Json, StringComparison.Ordinal);
        Assert.Equal(1, logger.Entries.Count(e => e.Message.Contains("committed edit", StringComparison.Ordinal)));
        Assert.All(liveEdit.Pushed, json => Assert.DoesNotContain("Rack_StudioPlate", json, StringComparison.Ordinal));

        vm.CloseCommand.Execute(null);
        Assert.DoesNotContain("Rack_StudioPlate", project.ToneDefinitions[0].Json, StringComparison.Ordinal);

        // Reopened: the slot is empty.
        var (again, _, _) = Open(project);
        Assert.DoesNotContain(again.Editor.GearSlots, s => s.SelectedOption.Gear?.Key == "Rack_StudioPlate");
    }

    /// <summary>
    ///     The tone list never shows the edited tone missing: a replace is one change, not a remove and an add, or the
    ///     tone playback converts the project in between and reports the tone gone (the resolved=1/resolved=2 flip).
    /// </summary>
    [Fact]
    public void AnEdit_ReplacesTheTone_InOneListChange_AndUndoToo()
    {
        var project = RocksmithToneProject();
        var (vm, _, _) = Open(project);
        var changes = new List<System.Collections.Specialized.NotifyCollectionChangedAction>();
        var missing = 0;
        project.ToneDefinitions.CollectionChanged += (_, e) =>
        {
            changes.Add(e.Action);
            if (!project.ToneDefinitions.Any(t => t.Key == "Lead")) missing++;
        };
        var slot = vm.Editor.GearSlots.Single(s => s.SelectedOption.Gear?.Key == "Rack_StudioPlate");

        slot.SelectedOption = slot.Options[0];
        vm.UndoCommand.Execute(null);

        Assert.Equal(0, missing);
        Assert.Equal([System.Collections.Specialized.NotifyCollectionChangedAction.Replace, System.Collections.Specialized.NotifyCollectionChangedAction.Replace], changes);
        Assert.Contains("Rack_StudioPlate", project.ToneDefinitions[0].Json, StringComparison.Ordinal);
    }

    private static (ToneDesignerViewModel Vm, FakeAppLogger Logger, RecordingLiveEdit LiveEdit) Open(ChartProject project)
    {
        var logger = new FakeAppLogger();
        var history = new HistoryService(logger);
        var chain = new FakeDspChainService([]);
        var edit = new ChartEditDialogServices(
            RecordingProxy.Create<IChartEditorSurface>().Proxy,
            history, new ProjectState { ActiveProject = project }, new FakeConfigurationService(),
            FakeLocalization.English(), logger, FixedChordNamingPolicy.Default);
        var liveEdit = new RecordingLiveEdit();
        var vm = new ToneDesignerViewModel(edit, new FakeFileStorageService(),
            FakeTonelabSession.Targets(new TonePreviewSession(chain, new DcRigApplier(chain))), new DialogMemory(),
            DotCharter.Services.Plugins.PackageFeatures.All, DotCharter.Tests.Presentation.Dialogs.NoOfflineRig.Instance, new ToneChartPlayback(liveEdit));
        return (vm, logger, liveEdit);
    }

    private sealed class RecordingLiveEdit : IChartToneLiveEdit
    {
        public List<string> Pushed { get; } = [];

        public void PreviewToneEdit(string key, string json) => Pushed.Add(json);

        public void EndToneEditPreview()
        {
        }
    }
}
