using DotCharter.Presentation;

namespace DotCharter.Tests.Presentation;

/// <summary>#1667: the timeline's pointer time and viewport width belong to the view, not to Services.</summary>
public sealed class TimelineViewStateTests
{
    [Fact]
    public void ThePointerTimeAndViewportWidthLiveOnTheViewState()
    {
        var view = new TimelineViewState { LastPointerTimeMs = 250, TimelineViewportWidthPx = 900 };

        Assert.Equal(250, view.LastPointerTimeMs);
        Assert.Equal(900, view.TimelineViewportWidthPx);
    }

    [Theory]
    [InlineData("LastPointerTimeMs")]
    [InlineData("TimelineViewportWidthPx")]
    public void ServicesStateNoLongerCarriesTheViewOnlyFields(string name)
    {
        Assert.Null(typeof(EditorUiState).GetProperty(name));
        Assert.Null(typeof(ProjectState).GetProperty(name));
    }
}
