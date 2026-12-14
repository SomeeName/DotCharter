namespace DotCharter.Tests.Services.Editing;

/// <summary>
///     Pasting tone changes into an arrangement ticks every tone they name that the arrangement does not use yet, in
///     the same undo step as the paste: otherwise the pasted change names a tone the game never switches to (D01).
/// </summary>
public sealed class ToneChangePasteTickTests
{
    [Theory]
    [InlineData("Paste")]
    [InlineData("SameType")]
    [InlineData("All")]
    public void PastedToneChanges_TickTheirTones_InTheSameUndoStep(string mode)
    {
        var h = new PasteReplacementHarness();
        var change = new ToneChange { Position = new FractionalPosition(2), ToneName = "Lead" };
        h.Arrangement.ToneChanges.Add(change);
        h.Arrangement.ToneNames.Add("Lead");
        h.Selection.SelectedTones.Add(change);
        var target = h.AddTarget();
        target.ToneNames.Add("Clean");
        var stepsBefore = h.History.GetUndoSteps().Count;

        h.PasteTo(target, mode, targetBeat: 8);

        Assert.Single(target.ToneChanges);
        Assert.Equal(["Clean", "Lead"], target.ToneNames);
        Assert.Equal(stepsBefore + 1, h.History.GetUndoSteps().Count);

        h.History.Undo();
        Assert.Empty(target.ToneChanges);
        Assert.Equal(["Clean"], target.ToneNames);
    }

    [Fact]
    public void PastingAToneAlreadyTicked_AddsNoTick()
    {
        var h = new PasteReplacementHarness();
        var change = new ToneChange { Position = new FractionalPosition(2), ToneName = "Lead" };
        h.Arrangement.ToneChanges.Add(change);
        h.Selection.SelectedTones.Add(change);
        var target = h.AddTarget();
        target.ToneNames.Add("lead");

        h.PasteTo(target, "Paste", targetBeat: 8);

        Assert.Single(target.ToneChanges);
        Assert.Equal(["lead"], target.ToneNames);
    }
}
