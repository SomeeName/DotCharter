using DotCharter.Presentation.Screens.Dialogs;

namespace DotCharter.Tests.Presentation.Dialogs;

/// <summary>
///     #1275: the Tone designer has no slot row any more. Each arrangement card shows every project tone with a tick (the
///     arrangement uses it) and a star (its default). Ticks and stars are undoable chart edits; an untick the chart still
///     needs is refused with the reason on the card; the card counts the tones and says when the Extended Range mod is needed.
/// </summary>
public sealed partial class ToneDesignerViewModelTests
{
    private static (ChartProject Project, Harness Harness, ToneDesignerViewModel Vm) OpenWithTicks()
    {
        var project = CreateProject();   // Lead: base clean, A clean, B dist
        foreach (var name in new[] { "clean", "dist" }) project.Arrangements[0].ToneNames.Add(name);
        foreach (var key in new[] { "clean", "dist", "solo" }) project.ToneDefinitions.Add(AuthoredTone(key, key));
        var harness = new Harness(project);
        return (project, harness, harness.Open());
    }

    private static ToneDesignerToneMark MarkOf(ToneDesignerViewModel vm, int row, string key) =>
        vm.Arrangements[row].Tones.Single(m => m.Key == key);

    [Fact]
    public void EachCard_ShowsEveryTone_WithItsTickAndStar_AndCountsTheTones()
    {
        var (project, _, vm) = OpenWithTicks();
        project.Arrangements[1].ToneNames.Add("ghost");   // ticked, but the project has no body for it
        vm = new Harness(project).Open();

        Assert.Equal(["Lead", "Bass"], vm.Arrangements.Select(a => a.Name));
        var lead = vm.Arrangements[0];
        Assert.Equal(["clean", "dist", "solo"], lead.Tones.Select(m => m.Key));
        Assert.Equal([true, true, false], lead.Tones.Select(m => m.IsTicked));
        Assert.Equal([true, false, false], lead.Tones.Select(m => m.IsDefault));
        Assert.Equal("Lead: 2 tones", lead.ToneCountText);
        Assert.False(lead.HasExtendedRangeNote);

        var bass = vm.Arrangements[1];
        Assert.Equal(["clean", "dist", "solo", "ghost"], bass.Tones.Select(m => m.Key));
        Assert.True(bass.Tones[^1].IsUndefined);
        Assert.True(bass.Tones[^1].IsTicked);
        Assert.Equal("Bass: 1 tone", bass.ToneCountText);
    }

    [Fact]
    public void ATickAndAnUntick_AreEachOneUndoStep()
    {
        var (project, harness, vm) = OpenWithTicks();
        var lead = project.Arrangements[0];

        MarkOf(vm, 0, "solo").IsTicked = true;
        Assert.Equal(["clean", "dist", "solo"], lead.ToneNames);
        Assert.Equal("Lead: 3 tones", vm.Arrangements[0].ToneCountText);

        MarkOf(vm, 0, "dist").IsTicked = false;
        Assert.Equal(["clean", "solo"], lead.ToneNames);
        Assert.Equal("", lead.ToneB);   // the old slot entry would keep it named
        Assert.False(MarkOf(vm, 0, "dist").IsTicked);
        Assert.Equal(2, harness.History.GetUndoSteps().Count);

        vm.UndoCommand.Execute(null);
        Assert.Equal(["clean", "dist", "solo"], lead.ToneNames);
        Assert.Equal("dist", lead.ToneB);
        Assert.True(MarkOf(vm, 0, "dist").IsTicked);
    }

    [Fact]
    public void UntickingAToneThatToneChangesUse_IsRefused_AndTheCardSaysWhy()
    {
        var (project, harness, vm) = OpenWithTicks();
        var lead = project.Arrangements[0];
        lead.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(2), ToneName = "dist" });
        lead.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(4), ToneName = "DIST" });

        var mark = MarkOf(vm, 0, "dist");
        var raised = new List<string?>();
        mark.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        mark.IsTicked = false;

        Assert.True(mark.IsTicked);
        Assert.Contains(nameof(mark.IsTicked), raised);   // the cleared box is told to show the tick again
        Assert.Equal(["clean", "dist"], lead.ToneNames);
        Assert.False(harness.History.CanUndo);
        Assert.True(vm.Arrangements[0].HasRefusalNote);
        Assert.Equal("dist stays ticked: tone changes still switch to it (2). Change or remove them first.", vm.Arrangements[0].RefusalNote);

        MarkOf(vm, 0, "solo").IsTicked = true;   // the next edit clears the note
        Assert.False(vm.Arrangements[0].HasRefusalNote);
    }

    [Fact]
    public void UntickingTheDefault_IsRefused_AndTheCardSaysWhy()
    {
        var (project, harness, vm) = OpenWithTicks();

        MarkOf(vm, 0, "clean").IsTicked = false;

        Assert.True(MarkOf(vm, 0, "clean").IsTicked);
        Assert.Equal("clean", project.Arrangements[0].ToneBase);
        Assert.False(harness.History.CanUndo);
        Assert.Equal("clean stays ticked: it is the default tone. Star another tone first.", vm.Arrangements[0].RefusalNote);
    }

    [Fact]
    public void StarringAnUntickedTone_TicksIt_AndMakesItTheDefault_InOneUndoStep()
    {
        var (project, harness, vm) = OpenWithTicks();
        var lead = project.Arrangements[0];

        MarkOf(vm, 0, "solo").IsDefault = true;

        Assert.Equal(("solo", "solo"), (lead.ToneBase, lead.StartingTone));
        Assert.Equal(["clean", "dist", "solo"], lead.ToneNames);   // the old default stays ticked
        Assert.True(MarkOf(vm, 0, "solo").IsTicked);
        Assert.True(MarkOf(vm, 0, "solo").IsDefault);
        Assert.False(MarkOf(vm, 0, "clean").IsDefault);
        Assert.Single(harness.History.GetUndoSteps());

        MarkOf(vm, 0, "solo").IsDefault = false;   // every arrangement keeps a default
        Assert.True(MarkOf(vm, 0, "solo").IsDefault);

        vm.UndoCommand.Execute(null);
        Assert.Equal("clean", lead.ToneBase);
        Assert.Equal(["clean", "dist"], lead.ToneNames);
        Assert.True(MarkOf(vm, 0, "clean").IsDefault);
    }

    [Fact]
    public void PastFiveSwitchedTones_TheCardSaysTheRestNeedTheExtendedRangeMod()
    {
        var project = CreateProject();
        var lead = project.Arrangements[0];
        lead.ToneB = "";
        string[] keys = ["clean", "t1", "t2", "t3", "t4", "t5"];
        foreach (var key in keys) project.ToneDefinitions.Add(AuthoredTone(key, key));
        for (var i = 1; i < 5; i++) lead.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(i), ToneName = keys[i] });
        foreach (var key in keys[..5]) lead.ToneNames.Add(key);
        var vm = new Harness(project).Open();
        var row = vm.Arrangements[0];
        Assert.Equal("Lead: 5 tones", row.ToneCountText);
        Assert.False(row.HasExtendedRangeNote);

        lead.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(6), ToneName = "t5" });
        MarkOf(vm, 0, "t5").IsTicked = true;

        Assert.Equal("Lead: 6 tones", row.ToneCountText);
        Assert.True(row.HasExtendedRangeNote);
        Assert.Equal("Switches between 6 tones. Without the Extended Range mod the game only switches between the first 5.", row.ExtendedRangeNote);
    }

    [Fact]
    public void EachMark_ShowsTheSlotExportGivesIt_AndFollowsTheToneChanges()
    {
        var (project, _, vm) = OpenWithTicks();   // Lead: base clean, old A clean, old B dist; clean and dist ticked
        var lead = project.Arrangements[0];

        Assert.Equal(["Base, Slot A", "Slot B", ""], vm.Arrangements[0].Tones.Select(m => m.SlotText));
        Assert.Equal([true, true, false], vm.Arrangements[0].Tones.Select(m => m.HasSlot));

        // Ticked but never switched to: no slot yet. A tone change to it gives it the next slot on the next refresh.
        MarkOf(vm, 0, "solo").IsTicked = true;
        Assert.Equal("", MarkOf(vm, 0, "solo").SlotText);
        lead.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(3), ToneName = "solo" });
        MarkOf(vm, 0, "solo").IsDefault = true;

        Assert.Equal(["Slot A", "Slot B", "Base, Slot C"], vm.Arrangements[0].Tones.Select(m => m.SlotText));
    }

    [Fact]
    public void ATonePastSlotZ_SaysItGetsNoSlot()
    {
        var localization = FakeLocalization.English();
        var plan = new ToneSlotPlan("base", ["a", "b"], ["late"]);

        Assert.Equal("Base", ToneDesignerArrangementItem.SlotText(plan, "BASE", localization));
        Assert.Equal("Slot B", ToneDesignerArrangementItem.SlotText(plan, "b", localization));
        Assert.Equal("No slot", ToneDesignerArrangementItem.SlotText(plan, "late", localization));
        Assert.Equal("", ToneDesignerArrangementItem.SlotText(plan, "other", localization));
    }
}
