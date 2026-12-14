namespace DotCharter.Tests.Services.Editing.Tempo;

/// <summary>Beat ▸ Fermata holds one beat longer; the later beats move, or stay from the next anchor or bar line on.</summary>
public sealed class FermataEditTests
{
    /// <summary>Three 4/4 bars at 120 BPM: a beat every 500 ms.</summary>
    private static List<BeatMarker> Grid() =>
    [
        .. Enumerable.Range(0, 12).Select(i => new BeatMarker
        {
            Time = i * 500.0, Bpm = 120, BeatsInMeasure = 4, NoteDenominator = 4, IsMeasure = i % 4 == 0
        })
    ];

    [Fact]
    public void A_hold_moves_every_later_beat_and_marks_the_beat()
    {
        var beats = Grid();

        Assert.Equal(FermataEditResult.Applied, FermataEdit.Apply(beats, 1, 250, keepLaterBeatsInPlace: false));

        Assert.Equal([0, 500, 1250, 1750, 2250], beats.Take(5).Select(b => b.Time));
        Assert.Equal(5750, beats[^1].Time);
        Assert.True(beats[1].HasFermata);
        Assert.Equal(80, beats[1].Bpm, 6);
        Assert.Equal(120, beats[2].Bpm);
        Assert.True(beats[1].IsAnchor && beats[2].IsAnchor);
    }

    [Fact]
    public void Keeping_later_beats_in_place_closes_up_the_beats_before_the_next_bar_line()
    {
        var beats = Grid();

        Assert.Equal(FermataEditResult.Applied, FermataEdit.Apply(beats, 1, 250, keepLaterBeatsInPlace: true));

        // Beats 2 and 3 share what is left before the bar line at 2000 ms: 750 ms, 375 ms each.
        Assert.Equal([0, 500, 1250, 1625, 2000, 2500], beats.Take(6).Select(b => b.Time));
        Assert.Equal(160, beats[2].Bpm, 6);
        Assert.Equal(5500, beats[^1].Time);
    }

    [Fact]
    public void Keeping_later_beats_in_place_holds_the_next_anchor_before_a_bar_line()
    {
        var beats = Grid();
        beats[6].IsAnchor = true;

        Assert.Equal(FermataEditResult.Applied, FermataEdit.Apply(beats, 3, 500, keepLaterBeatsInPlace: true));

        Assert.Equal(3000, beats[6].Time);
        Assert.Equal(2500, beats[4].Time); // beat 4 comes 500 ms later, and beats 4 and 5 share the 500 ms left
        Assert.Equal(2750, beats[5].Time);
    }

    [Fact]
    public void A_factor_is_a_share_of_the_beat()
    {
        var beats = Grid();

        Assert.Equal(500, FermataEdit.ExtraMsForFactor(beats, 2, 2), 6);
        Assert.Equal(250, FermataEdit.ExtraMsForFactor(beats, 2, 1.5), 6);
    }

    [Fact]
    public void A_hold_that_does_not_fit_changes_nothing()
    {
        var beats = Grid();
        var before = beats.Select(b => (b.Time, b.Bpm, b.IsAnchor, b.HasFermata)).ToList();

        Assert.Equal(FermataEditResult.NoSuchBeat, FermataEdit.Apply(beats, 11, 100, false));
        Assert.Equal(FermataEditResult.BadLength, FermataEdit.Apply(beats, 1, 0, false));
        Assert.Equal(FermataEditResult.BadLength, FermataEdit.Apply(beats, 1, double.NaN, false));
        Assert.Equal(FermataEditResult.NoRoom, FermataEdit.Apply(beats, 1, 1000, true));
        Assert.Equal(FermataEditResult.NothingToHold, FermataEdit.Apply(beats, 9, 100, true));

        Assert.Equal(before, beats.Select(b => (b.Time, b.Bpm, b.IsAnchor, b.HasFermata)));
    }
}
