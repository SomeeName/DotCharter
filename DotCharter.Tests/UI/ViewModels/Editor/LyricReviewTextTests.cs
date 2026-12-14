using DotCharter.Core.Domain.Vocals;
using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>The Lyrics tab names every review reason of the selected syllable, the unplaced stretch included.</summary>
public sealed class LyricReviewTextTests
{
    [Fact]
    public void AnUnplacedSyllableSaysTheModelsCouldNotHearIt()
    {
        var localization = FakeLocalization.English();
        var lyric = new LyricEvent { Text = "la", AlignmentConfidence = 0.01, ReviewReasons = LyricReviewReason.Unplaced };

        var text = LyricReviewText.Format(lyric, localization);

        Assert.Contains(localization["Inspector_Lyrics_ReviewUnplaced"], text);
    }
}
