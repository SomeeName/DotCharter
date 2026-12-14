using System.Text.Json;
using DotCharter.Services.Editing.Tracks;
using DotCharter.UI.Editing.Tracks;

namespace DotCharter.Tests.UI;

/// <summary>Song-wide lyrics occupy the active timeline's ribbon and never a stacked track's ribbon.</summary>
public sealed class StackedTrackRibbonTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void StackedRibbonsGiveLyricsNoHeight_RegardlessOfRestoredVisibility(bool lyrics, bool autoHide, bool compact)
    {
        var visibility = JsonSerializer.Deserialize<RibbonVisibility>(lyrics ? "{\"ShowLyrics\":true}" : "{\"ShowLyrics\":false}")!;
        visibility.AutoHideEmpty = autoHide;
        visibility.CompactRows = compact;
        var content = new RibbonContent(2, true, true, true, true);

        var stacked = RibbonLaneRules.Compose(visibility, content, isStacked: true);
        var active = RibbonLaneRules.Compose(visibility, content);

        Assert.False(stacked.ShowLyrics);
        // Showlights are song-wide too (#1065): with auto-hide off the active ribbon keeps their empty row.
        Assert.False(stacked.ShowShowlights);
        // The tempo lane (#1488) is song-wide as well: only the active timeline has it.
        Assert.Equal(active.Lanes & ~(RibbonLanes.Lyrics | RibbonLanes.Showlights | RibbonLanes.Tempo | RibbonLanes.TempoOpen), stacked.Lanes);
        Assert.False(stacked.ShowTempoLane);
        Assert.Equal(lyrics, active.ShowLyrics);
        Assert.Equal(!autoHide, active.ShowShowlights);
        var songWideRows = (lyrics ? 1 : 0) + (active.ShowShowlights ? 1 : 0);
        Assert.Equal(songWideRows * active.RowPitch + active.TempoHeight, active.TotalHeight - stacked.TotalHeight);
        Assert.Equal(lyrics, visibility.ShowLyrics);
    }

    [Fact]
    public void ShowAllLanesCannotRestoreLyricsToAStackedRibbon()
    {
        var visibility = new RibbonVisibility { ShowLyrics = false };
        visibility.ShowAllLanes();
        var content = new RibbonContent(2, true, true, true);
        Assert.True(RibbonLaneRules.Compose(visibility, content).ShowLyrics);
        Assert.False(RibbonLaneRules.Compose(visibility, content, isStacked: true).ShowLyrics);
    }
}
