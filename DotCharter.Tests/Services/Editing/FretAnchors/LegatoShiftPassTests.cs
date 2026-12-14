using DotCharter.Services.Editing.FretAnchors;

namespace DotCharter.Tests.Services.Editing.FretAnchors;

/// <summary>
///     #1546: the generator never moves the hand on a hammer-on or pull-off (D53). <see cref="LegatoShiftPass" /> moves
///     such a change onto the picked note when that note fits the new FHP, else past the legato run when the FHP before it
///     already holds the run, else widens the FHP before it (up to five frets) and moves the change past the run.
/// </summary>
public sealed class LegatoShiftPassTests
{
    private static GuitarNote Note(int beat, int fret, HopoType hopo = HopoType.None) =>
        new() { Position = new FractionalPosition(beat), StringIndex = 2, Fret = fret, Hopo = hopo };

    private static string Run(ChartLevel level, params (int Beat, int Fret)[] anchors)
    {
        var list = anchors.Select(a => new FretAnchor(new FractionalPosition(a.Beat), a.Fret, 4)).ToList();
        LegatoShiftPass.Apply(list, level);
        return string.Join(" ", list.Select(a => $"{a.Position.BeatId}:{a.Fret}w{a.Width}"));
    }

    private static ChartLevel Level(params GuitarNote[] notes)
    {
        var level = new ChartLevel();
        foreach (var n in notes) level.Notes.Add(n);
        return level;
    }

    [Fact]
    public void APickedNoteThatFitsTheNewFhp_TakesTheChange()
    {
        // FHP 3 for the 3, then picked 7 and hammer-on 9 with the change on the hammer-on: it moves onto the 7.
        var level = Level(Note(0, 3), Note(1, 7), Note(2, 9, HopoType.HammerOn), Note(3, 8));
        Assert.Equal("0:3w4 1:7w4", Run(level, (0, 3), (2, 7)));
    }

    [Fact]
    public void AnOldFhpThatHoldsTheRun_KeepsIt_AndTheChangeMovesPastTheRun()
    {
        // Picked 3 under FHP 3, hammer-on 5 (FHP 3 holds it), then 7: the change to 5 moves onto the 7.
        var level = Level(Note(0, 3), Note(1, 5, HopoType.HammerOn), Note(2, 7), Note(3, 5));
        Assert.Equal("0:3w4 2:5w4", Run(level, (0, 3), (1, 5)));

        // The next FHP comes first: the change goes.
        Assert.Equal("0:3w4 2:6w4", Run(level, (0, 3), (1, 5), (2, 6)));
    }

    [Fact]
    public void ARunNeitherFhpHolds_WidensTheOldFhp_UpToFiveFrets()
    {
        // 20, 18 and 19 under FHP 18, then a hammer-on to 17 with the change to 15 on it. The 19 does not fit 15 and
        // FHP 18 cannot hold the 17, so FHP 18 moves down to 17 (17 to 20 holds all four) and the change to 15 moves
        // onto the picked 15.
        var level = Level(Note(0, 20), Note(1, 18), Note(2, 19), Note(3, 17, HopoType.HammerOn), Note(4, 15));
        Assert.Equal("0:17w4 4:15w4", Run(level, (0, 18), (3, 15)));

        // Seven frets apart is too wide: the change stays and D53 reports it.
        level = Level(Note(0, 22), Note(1, 19), Note(2, 16, HopoType.HammerOn), Note(3, 15));
        Assert.Equal("0:19w4 2:15w4", Run(level, (0, 19), (2, 15)));
    }
}
