// The Tone designer's export of one tone to a file, and moving gear between slots.
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Services.Editing.Tones;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tests.Presentation.Dialogs;

public sealed partial class ToneDesignerViewModelTests
{
    private static Task Export(ToneDesignerViewModel vm) =>
        ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)vm.ExportToneCommand).ExecuteAsync(null);

    /// <summary>#1143: the file holds the tone as it is on screen, a buffered knob included, and our own reader takes it back.</summary>
    [Theory]
    [InlineData("out.tone2014.json", "out.tone2014.json")]
    [InlineData("out.tone2014.xml", "out.tone2014.xml")]
    [InlineData("out", "out.tone2014.json")]
    public async Task Export_WritesTheBufferedEdit_AndTheImportReadsTheSameTone(string picked, string written)
    {
        var (project, harness, vm) = OpenRocksmithTone();
        var before = project.ToneDefinitions[0].Json;
        var knob = vm.Editor.GearSlots.First(s => s is { HasGear: true, Knobs.Count: > 0 }).Knobs[0];
        knob.Value = knob.Value == knob.Minimum ? knob.Maximum : knob.Minimum;
        harness.Storage.NextSaveFile = Path.Combine(_tempDir, picked);

        await Export(vm);

        Assert.Contains(written, vm.ImportStatus, StringComparison.Ordinal);
        Assert.NotEqual(before, project.ToneDefinitions[0].Json);
        var expected = Parse(project);
        var read = Assert.Single(await ToneFileImport.ReadAsync(Path.Combine(_tempDir, written), TestContext.Current.CancellationToken));
        Assert.True(RsToneJsonParser.TryParse(read.Json, out var actual));
        Assert.Equal(("Lead", expected.VolumeDb), (actual!.Key, actual.VolumeDb));
        Assert.Equal(expected.ToneDescriptors, actual.ToneDescriptors);
        Assert.Equal(GearOf(expected), GearOf(actual));
    }

    [Fact]
    public async Task Export_NeedsASelectedTone_ACancelledPickerWritesNothing_AndAnUnwritablePathIsSaid()
    {
        Assert.False(new Harness(CreateProject()).Open().ExportToneCommand.CanExecute(null));
        var (_, harness, vm) = OpenRocksmithTone();
        Assert.True(vm.ExportToneCommand.CanExecute(null));

        harness.Storage.NextSaveFile = null;
        await Export(vm);
        Assert.Equal("", vm.ImportStatus);

        // A folder stands where the file should go.
        harness.Storage.NextSaveFile = Directory.CreateDirectory(Path.Combine(_tempDir, "t.json")).FullName;
        await Export(vm);
        Assert.StartsWith("Could not save the tone:", vm.ImportStatus, StringComparison.Ordinal);
    }

    /// <summary>#1143: gear moves to another slot with its knobs, a filled slot swaps, and it is one undo step.</summary>
    [Fact]
    public void MovingGear_TakesItsKnobs_SwapsAFilledSlot_AndIsOneUndoStep()
    {
        var (project, harness, vm) = OpenRocksmithTone();
        var rack1 = SlotOf(vm, "Rack_StudioEQ");
        var rack3 = SlotOf(vm, "Rack_StudioPlate");
        var depth = harness.History.GetUndoSteps().Count;

        Assert.True(vm.Editor.MoveGear(rack3, rack1));
        Assert.Same(rack1, vm.Editor.SelectedGearSlot);
        vm.CloseCommand.Execute(null);

        var racks = Parse(project).Racks.ToDictionary(r => r.SlotIndex);
        Assert.Equal(("Rack_StudioPlate", 8.5f), (racks[1].GearKey, racks[1].KnobValues["Rack_StudioPlate_Time"]));
        Assert.Equal(("Rack_StudioEQ", 1.5f), (racks[3].GearKey, racks[3].KnobValues["Rack_StudioEQ_Bass"]));
        Assert.Equal(depth + 1, harness.History.GetUndoSteps().Count);
        harness.History.Undo();
        Assert.Equal("Rack_StudioEQ", Parse(project).Racks.Single(r => r.SlotIndex == 1).GearKey);
    }

    [Fact]
    public void MovingGear_WhereItDoesNotFit_IsRefusedInWords_AndChangesNothing()
    {
        var (project, harness, vm) = OpenRocksmithTone();
        var editor = vm.Editor;
        var pedal = SlotOf(vm, "Pedal_EQ5");
        var rack = SlotOf(vm, "Rack_StudioEQ");
        var amp = SlotOf(vm, "Amp_MarshallDSL100H");
        var depth = harness.History.GetUndoSteps().Count;

        Assert.False(editor.CanMoveGear(pedal, rack));
        Assert.False(editor.MoveGear(pedal, rack));
        Assert.Contains(rack.Label, editor.GearMoveNote, StringComparison.Ordinal);
        Assert.True(editor.HasGearMoveNote);
        Assert.False(editor.MoveGearBy(amp, 1));
        Assert.StartsWith("No slot below", editor.GearMoveNote, StringComparison.Ordinal);
        Assert.False(editor.MoveGearBy(amp, -1));
        Assert.StartsWith("No slot above", editor.GearMoveNote, StringComparison.Ordinal);
        Assert.False(editor.MoveGear(editor.GearSlots.First(s => !s.HasGear), rack));

        vm.CloseCommand.Execute(null);
        Assert.Equal(depth, harness.History.GetUndoSteps().Count);
        Assert.Equal(ToneDesignerGearRemoveTests.RocksmithToneJson, project.ToneDefinitions[0].Json);
    }

    private static (ChartProject Project, Harness Harness, ToneDesignerViewModel Vm) OpenRocksmithTone()
    {
        var project = ToneDesignerGearRemoveTests.RocksmithToneProject();
        var harness = new Harness(project);
        var vm = harness.Open();
        vm.SelectedTone = vm.ProjectTones[0];
        return (project, harness, vm);
    }

    private static ToneGearSlot SlotOf(ToneDesignerViewModel vm, string gearKey) =>
        vm.Editor.GearSlots.Single(s => s.SelectedOption.Gear?.Key == gearKey);

    private static RsTone Parse(ChartProject project)
    {
        Assert.True(RsToneJsonParser.TryParse(project.ToneDefinitions[0].Json, out var tone));
        return tone!;
    }

    private static List<string> GearOf(RsTone tone)
    {
        var gear = new List<(string Slot, RsGear Gear)> { ("amp", tone.Amp), ("cab", tone.Cabinet) };
        gear.AddRange(tone.PrePedals.Select(p => ("pre" + p.SlotIndex, (RsGear)p)));
        gear.AddRange(tone.PostPedals.Select(p => ("post" + p.SlotIndex, (RsGear)p)));
        gear.AddRange(tone.Racks.Select(p => ("rack" + p.SlotIndex, (RsGear)p)));
        return gear.Select(g => $"{g.Slot} {g.Gear.GearKey} " + string.Join(';',
            g.Gear.KnobValues.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => FormattableString.Invariant($"{k.Key}={k.Value}")))).ToList();
    }
}
