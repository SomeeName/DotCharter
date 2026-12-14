using DotCharter.UI.Controls.InspectorV3;

namespace DotCharter.Tests.UI.Controls.InspectorV3;

/// <summary>The segment widths follow CSS <c>minmax(max-content, 1fr)</c>: an even share, never under a caption.</summary>
public sealed class InspectorV3SegPanelTests
{
    [Fact]
    public void WithRoomToSpare_EverySegmentTakesTheSameShare() =>
        Assert.Equal([100.0, 100.0, 100.0], InspectorV3SegPanel.Widths([40, 60, 30], 300));

    [Fact]
    public void ALongCaption_KeepsItsWidth_AndTheOthersShareWhatIsLeft() =>
        Assert.Equal([120.0, 40.0, 40.0], InspectorV3SegPanel.Widths([120, 30, 35], 200));

    [Fact]
    public void WithTooLittleRoom_NoCaptionIsCut() =>
        Assert.Equal([120.0, 30.0, 35.0], InspectorV3SegPanel.Widths([120, 30, 35], 100));
}
