using DotCharter.Tone.UI.ViewModels.PlayMode;

namespace DotCharter.Tests.UI.ViewModels.PlayMode;

/// <summary>The rig's seat list on its own: which seats survive a
/// replace and which one stays selected. Pure, no board, no Avalonia.</summary>
public sealed class RigSeatRosterTests
{
    [Fact]
    public void StartsWithTheOneSinglePlayerSeat_AndOffersNoPicker()
    {
        var roster = new RigSeatRoster();

        Assert.Equal([new RigSeatOption(0, "Player 1")], roster.Seats);
        Assert.False(roster.HasMultipleSeats);
    }

    [Fact]
    public void Replace_DropsSeatsTheEngineCannotHost_AndSortsByPlayer()
    {
        var roster = new RigSeatRoster();

        roster.Replace([new(3, "Four"), new(1, "Two"), new(-1, "Bad"), new(0, "One")], ceiling: 2, keepPlayer: 0);

        Assert.Equal([0, 1], roster.Seats.Select(s => s.Player));
        Assert.True(roster.HasMultipleSeats);
    }

    [Fact]
    public void Replace_KeepsTheCurrentSeatWhenItSurvives_ElseTheFirst()
    {
        var roster = new RigSeatRoster();

        var kept = roster.Replace([new(0, "A"), new(1, "B (renamed)")], ceiling: 4, keepPlayer: 1);
        Assert.Equal(new RigSeatOption(1, "B (renamed)"), kept);

        var fallback = roster.Replace([new(0, "A"), new(2, "C")], ceiling: 4, keepPlayer: 1);
        Assert.Equal(0, fallback.Player);
    }

    [Fact]
    public void Replace_WithNothingHostable_CollapsesToTheSinglePlayerSeat()
    {
        var roster = new RigSeatRoster();
        roster.Replace([new(0, "A"), new(1, "B")], ceiling: 2, keepPlayer: 0);

        var target = roster.Replace(null, ceiling: 2, keepPlayer: 1);

        Assert.Equal(new RigSeatOption(0, "Player 1"), target);
        Assert.Single(roster.Seats);
    }
}
