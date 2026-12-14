using DotCharter.Services.Audio.LivePlay;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     The coalescing channel's forward merge: a pending snapshot replaced by a
///     newer one loses no list item or edge flag, scalars keep the newest value,
///     a run boundary drops everything but a calibration outcome, and the monitor
///     lines stay capped.
/// </summary>
public sealed class LivePlayTickUiStateTests
{
    [Fact]
    public void ScalarsTheNewTickLacks_AreCarriedForward()
    {
        var old = new LivePlayTickUiState { HasStats = true, Score = 10, Hits = 2, HasVerdict = true, LastFeedback = "hit" };
        var incoming = new LivePlayTickUiState { HasTiming = true, TimingLabel = "LATE" };

        var merged = LivePlayTickUiState.Merge(old, incoming, logCap: 80);

        Assert.True(merged.HasStats);
        Assert.Equal(10, merged.Score);
        Assert.Equal(2, merged.Hits);
        Assert.Equal("hit", merged.LastFeedback);
        Assert.Equal("LATE", merged.TimingLabel);
    }

    [Fact]
    public void TheNewerScalar_Wins()
    {
        var old = new LivePlayTickUiState { HasStats = true, Score = 10, InputSilent = true };
        var incoming = new LivePlayTickUiState { HasStats = true, Score = 20, InputSilent = false };

        var merged = LivePlayTickUiState.Merge(old, incoming, logCap: 80);

        Assert.Equal(20, merged.Score);
        Assert.False(merged.InputSilent);
    }

    [Fact]
    public void Lists_KeepTheOldItemsFirst()
    {
        var old = new LivePlayTickUiState { MissLines = ["a"], LogLines = [Entry("1")] };
        var incoming = new LivePlayTickUiState { MissLines = ["b"], LogLines = [Entry("2")] };

        var merged = LivePlayTickUiState.Merge(old, incoming, logCap: 80);

        Assert.Equal(["a", "b"], merged.MissLines!);
        Assert.Equal(["1", "2"], merged.LogLines!.Select(e => e.Text));
    }

    [Fact]
    public void APassReset_SupersedesTheQueuedMisses()
    {
        var old = new LivePlayTickUiState { MissLines = ["stale"] };
        var incoming = new LivePlayTickUiState { MissReset = ["fresh"] };

        var merged = LivePlayTickUiState.Merge(old, incoming, logCap: 80);

        Assert.Null(merged.MissLines);
        Assert.Equal(["fresh"], merged.MissReset!);
    }

    [Fact]
    public void MonitorLines_AreCappedToTheNewest()
    {
        var old = new LivePlayTickUiState { LogLines = [Entry("1"), Entry("2")] };
        var incoming = new LivePlayTickUiState { LogLines = [Entry("3")] };

        var merged = LivePlayTickUiState.Merge(old, incoming, logCap: 2);

        Assert.Equal(["2", "3"], merged.LogLines!.Select(e => e.Text));
    }

    [Fact]
    public void ARunBoundary_DropsTheOldPayload_ButKeepsACalibrationOutcome()
    {
        var old = new LivePlayTickUiState
        {
            Epoch = 1, HasStats = true, Score = 10, MissLines = ["x"], CalibrationFinished = true,
            CalibrationResultMs = 42
        };
        var incoming = new LivePlayTickUiState { Epoch = 2 };

        var merged = LivePlayTickUiState.Merge(old, incoming, logCap: 80);

        Assert.False(merged.HasStats);
        Assert.Null(merged.MissLines);
        Assert.True(merged.CalibrationFinished);
        Assert.Equal(42, merged.CalibrationResultMs);
    }

    [Fact]
    public void HasContent_SeesEveryFlag()
    {
        Assert.False(new LivePlayTickUiState().HasContent);
        Assert.True(new LivePlayTickUiState { SectionsChanged = true }.HasContent);
        Assert.True(new LivePlayTickUiState { CalibrationFinished = true }.HasContent);
    }

    private static LiveDetectionEntry Entry(string text) => new(text, false, false);
}
