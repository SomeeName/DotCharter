using DotCharter.Core.Domain.Vocals;
using DotCharter.Services.Audio.Lyrics;

namespace DotCharter.Tests.Services.Audio.Lyrics;

/// <summary>The status line names the lines an auto-sync could not place, neighbours joined into ranges.</summary>
public sealed class LyricUnplacedLinesTests
{
    [Fact]
    public void NeighbouringLinesJoinIntoRanges()
    {
        bool[] unplaced = [false, true, true, true, false, true, false, true, true];

        var text = LyricUnplacedLines.Describe([.. unplaced.Select(Phrase)]);

        Assert.Equal("2–4, 6, 8–9", text);
    }

    [Fact]
    public void NothingUnplacedSaysNothing() =>
        Assert.Equal("", LyricUnplacedLines.Describe([Phrase(false), Phrase(false)]));

    private static LyricPhrase Phrase(bool unplaced)
    {
        var phrase = new LyricPhrase();
        phrase.Lyrics.Add(new LyricEvent { Text = "la", ReviewReasons = LyricReviewReason.LowScore });
        phrase.Lyrics.Add(new LyricEvent { Text = "la", ReviewReasons = unplaced ? LyricReviewReason.Unplaced : LyricReviewReason.None });
        return phrase;
    }
}
