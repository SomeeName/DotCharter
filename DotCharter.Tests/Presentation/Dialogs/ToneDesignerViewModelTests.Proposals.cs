using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Presentation.Dialogs;

/// <summary>
///     #1144: an AI app's tone proposal and the designer. A key that is typed but not left yet is the designer's only
///     unwritten edit, and an outside change drops it, so the review block waits for the dialog to close. Closing writes
///     the key first, and then the proposal is checked against what the project holds.
/// </summary>
public sealed partial class ToneDesignerViewModelTests
{
    [Fact]
    public void AnOutsideChange_WhileAKeyIsBeingTyped_WouldDropIt_WhichIsWhyApplyWaits()
    {
        var (project, harness, vm) = OpenWithClean();
        var id = HoldVolumeEdit(harness, project, ToneProposalFixture.AddTone(project, "crunch"), out var host);
        vm.Editor.EditKey = "clean_v2";

        Assert.Equal(ChartProposalApplyResult.Applied, host.Apply(id, project, harness.History));
        vm.CloseCommand.Execute(null);

        Assert.Equal("clean", project.ToneDefinitions[0].Key);
    }

    [Fact]
    public void ClosingTheDesigner_WritesTheTypedKey_AndAProposalForAnotherToneStillApplies()
    {
        var (project, harness, vm) = OpenWithClean();
        var id = HoldVolumeEdit(harness, project, ToneProposalFixture.AddTone(project, "crunch"), out var host);
        vm.Editor.EditKey = "clean_v2";

        vm.CloseCommand.Execute(null);

        Assert.Equal(ChartProposalApplyResult.Applied, host.Apply(id, project, harness.History));
        Assert.Equal(["clean_v2", "crunch"], project.ToneDefinitions.Select(t => t.Key));
        Assert.Contains("-9.000", project.ToneDefinitions[1].Json, StringComparison.Ordinal);
        Assert.Equal(2, harness.History.GetUndoSteps().Count);
    }

    [Fact]
    public void ClosingTheDesigner_MakesAProposalForTheEditedTone_Stale_AndTheEditStays()
    {
        var (project, harness, vm) = OpenWithClean();
        var id = HoldVolumeEdit(harness, project, project.ToneDefinitions[0], out var host);
        vm.Editor.EditKey = "clean_v2";

        vm.CloseCommand.Execute(null);

        var body = project.ToneDefinitions[0].Json;
        Assert.Equal(ChartProposalApplyResult.Stale, host.Apply(id, project, harness.History));
        Assert.Equal(("clean_v2", body), (project.ToneDefinitions[0].Key, project.ToneDefinitions[0].Json));
    }

    private static string HoldVolumeEdit(Harness harness, ChartProject project, ToneDefinition tone, out ChartProposalHost host)
    {
        Assert.Empty(harness.History.GetUndoSteps());
        host = new ChartProposalFixture().Host;
        var request = ToneProposalFixture.Edit(tone);
        var verdict = host.Propose(project, request with { Tone = request.Tone! with { VolumeDb = -9 } });
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(r => r.Reason)));
        return verdict.Proposal!.Id;
    }
}
