using DotCharter.Services.Editing.FretAnchors;

namespace DotCharter.Tests.Services.Editing.FretAnchors;

/// <summary>
///     #1373: a grip a hand-shape generator mints under an FHP below its index finger is fingered the way the anchor
///     plays it, so the new shape states no finger 1 that E04 reports.
/// </summary>
public sealed class FollowAnchorTests
{
    private static ChordTemplate Grip(params (int String, int Fret, int Finger)[] strings)
    {
        var t = new ChordTemplate { Id = -1 };
        foreach (var (s, fret, finger) in strings)
        {
            t.Frets[s] = fret;
            t.Fingers[s] = finger;
        }

        return t;
    }

    private static string Fingers(ChordTemplate t) => string.Join(",", t.Fingers.OrderBy(f => f.Key).Select(f => $"{f.Key}:{f.Value}"));

    [Fact]
    public void ASuggestionTheHandCanShiftMovesUpAsAFollowedVariant()
    {
        var grip = Grip((2, 5, 1));

        Assert.True(ChordFingeringFollower.FollowAnchor(grip, new FretAnchor(default, 3, 4), 0));
        Assert.Equal("2:3", Fingers(grip));
        Assert.True(grip.FollowedFingering);
    }

    [Fact]
    public void ASuggestionTooWideToShiftTakesOneFingerPerFretFromTheAnchor()
    {
        // Index and ring on frets 5 and 6: shifted two frets the ring finger would be a fifth finger.
        var grip = Grip((2, 5, 1), (3, 6, 3));

        Assert.True(ChordFingeringFollower.FollowAnchor(grip, new FretAnchor(default, 3, 4), 0));
        Assert.Equal("2:3,3:4", Fingers(grip));
        Assert.False(grip.FollowedFingering);
    }

    [Theory]
    [InlineData(5)] // the anchor already sits on the index
    [InlineData(6)] // the anchor is above it: nothing to follow
    public void AGripTheAnchorDoesNotSitBelowIsLeftAlone(int anchorFret)
    {
        var grip = Grip((2, 5, 1), (3, 7, 3));

        Assert.False(ChordFingeringFollower.FollowAnchor(grip, new FretAnchor(default, anchorFret, 4), 0));
        Assert.Equal("2:1,3:3", Fingers(grip));
    }

    [Fact]
    public void AGripOutOfTheAnchorsReachIsLeftAlone()
    {
        // Fret 7 under an FHP on fret 3 is no finger of that hand.
        var grip = Grip((2, 5, 1), (3, 7, 3));

        Assert.False(ChordFingeringFollower.FollowAnchor(grip, new FretAnchor(default, 3, 4), 0));
        Assert.Equal("2:1,3:3", Fingers(grip));
        Assert.False(ChordFingeringFollower.FollowAnchor(grip, null, 0));
    }
}
