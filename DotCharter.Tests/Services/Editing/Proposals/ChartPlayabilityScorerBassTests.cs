using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     <see cref="ChartPlayabilityScorer" />'s bass mode (#1427): one finger per fret, slaps on the index, pops under the
///     ring finger, the same finger through a slide. Strings 0 to 3 are E, A, D and G; a note on every beat.
/// </summary>
public sealed class ChartPlayabilityScorerBassTests
{
    private const int E = 0;
    private const int A = 1;
    private const int D = 2;
    private const int G = 3;

    private static readonly IList<BeatMarker> Beats = new ChartProposalFixture().Project.Beats;

    [Fact]
    public void Guitar_scoring_of_the_proposal_fixture_is_unchanged()
    {
        var fixture = new ChartProposalFixture();

        var score = ChartPlayabilityScorer.Score(fixture.Arrangement, 0, fixture.Project.Beats, ChartProposalFixture.At(0), null,
            new PlayabilityCandidate(null, null), fixture.Fingering);

        Assert.False(score.Bass);
        Assert.Equal("42|2|4|6|3|0|5",
            $"{score.Score}|{score.Shifts}|{score.FretsMoved}|{score.LargestStretch}|{score.OverStretch}|{score.Conflicts.Count}|{score.Findings.Count}");
    }

    [Fact]
    public void Moving_6_and_7_on_the_A_string_to_11_and_12_on_the_E_string_removes_the_shift_and_scores_better()
    {
        // Same pitches; each chart has the FHP its notes need.
        var before = Bass([(E, 10), (E, 12), (A, 6), (A, 7), (E, 10), (E, 12), (E, 10), (E, 12)], [(0, 10), (2, 6), (4, 10)]);
        var after = Bass([(E, 10), (E, 12), (E, 11), (E, 12), (E, 10), (E, 12), (E, 10), (E, 12)], [(0, 10)]);

        var (bassBefore, bassAfter) = (Score(before), Score(after));

        Assert.True(bassBefore.Bass);
        Assert.Equal((2, 8), (bassBefore.Shifts, bassBefore.FretsMoved));
        Assert.Equal((0, 0), (bassAfter.Shifts, bassAfter.FretsMoved));
        Assert.True(bassAfter.Score < bassBefore.Score, $"after {bassAfter.Score}, before {bassBefore.Score}");
    }

    [Fact]
    public void The_bass_hand_reads_the_notes_so_it_sees_the_string_move_where_the_FHP_does_not()
    {
        // No FHP at all: the guitar hand reads only the FHP and scores the two alike.
        var before = Bass([(E, 10), (E, 12), (A, 6), (A, 7), (E, 10), (E, 12), (E, 10), (E, 12)]);
        var after = Bass([(E, 10), (E, 12), (E, 11), (E, 12), (E, 10), (E, 12), (E, 10), (E, 12)]);

        Assert.Equal(Score(before, bass: false).Score, Score(after, bass: false).Score);
        Assert.Equal(2, Score(before).Shifts);
        Assert.Equal(0, Score(after).Shifts);
        Assert.True(Score(after).Score < Score(before).Score);
    }

    [Fact]
    public void A_smaller_shift_scores_better_than_a_larger_one()
    {
        var near = Score(Bass([(E, 5), (E, 6), (E, 9), (E, 10)]));
        var far = Score(Bass([(E, 5), (E, 6), (E, 12), (E, 13)]));

        Assert.Equal((1, 2), (near.Shifts, near.FretsMoved));
        Assert.Equal((1, 5), (far.Shifts, far.FretsMoved));
        Assert.True(near.Score < far.Score);
    }

    [Fact]
    public void A_slap_and_the_pop_two_frets_up_sit_under_one_hand()
    {
        var octaves = Bass([(E, 5), (D, 7), (E, 5), (D, 7), (E, 7), (D, 9), (E, 7), (D, 9)]);
        Pick(octaves, 0, 2, 4, 6, BassPickingType.Slap);
        Pick(octaves, 1, 3, 5, 7, BassPickingType.Pop);

        var score = Score(octaves);

        Assert.Equal((1, 2), (score.Shifts, score.FretsMoved));
    }

    [Fact]
    public void A_slap_is_played_by_the_index_finger()
    {
        var plain = Bass([(E, 3), (E, 5)]);
        var slapped = Bass([(E, 3), (E, 5)]);
        Pick(slapped, 1, BassPickingType.Slap);

        Assert.Equal(0, Score(plain).Shifts);
        Assert.Equal((1, 2), (Score(slapped).Shifts, Score(slapped).FretsMoved));
    }

    [Fact]
    public void A_pop_out_of_reach_lands_under_the_ring_finger()
    {
        // Slap 5, pop 10 (hand to 8, ring on 10), slap 8: the hand is already there.
        var arrangement = Bass([(E, 5), (G, 10), (E, 8)]);
        Pick(arrangement, 0, 2, BassPickingType.Slap);
        Pick(arrangement, 1, BassPickingType.Pop);

        var score = Score(arrangement);

        Assert.Equal((1, 3), (score.Shifts, score.FretsMoved));
    }

    [Fact]
    public void The_hand_travels_with_a_slide_and_the_notes_after_it_cost_no_shift()
    {
        var slid = Bass([(A, 5), (A, 9), (A, 10)]);
        slid.Levels[0].Notes[0].SlideTo = 9;
        var jumped = Bass([(A, 5), (A, 9), (A, 10)]);

        Assert.Equal((0, 0), (Score(slid).Shifts, Score(slid).FretsMoved));
        Assert.Equal(1, Score(jumped).Shifts);
        Assert.True(Score(slid).Score < Score(jumped).Score);
    }

    [Fact]
    public void A_slide_keeps_its_finger_so_a_pinky_slide_lands_the_hand_below_the_slide_end()
    {
        // Hand on 2; 5 is the pinky; the slide to 9 leaves the index on 6, so 10 needs a shift.
        var arrangement = Bass([(A, 2), (A, 5), (A, 9), (A, 10)]);
        arrangement.Levels[0].Notes[1].SlideTo = 9;

        var score = Score(arrangement);

        Assert.Equal((1, 1), (score.Shifts, score.FretsMoved));
    }

    [Fact]
    public void The_hand_takes_the_cheapest_way_through_not_the_one_that_looks_best_one_move_ahead()
    {
        // 4 and 6 fit under a hand on 3 or on 4. Staying on 4 (the nearest) makes the 2 that follows a two-fret shift;
        // the hand on 3 gets there with one fret.
        var score = Score(Bass([(E, 4), (E, 6), (E, 2)]));

        Assert.Equal((1, 1), (score.Shifts, score.FretsMoved));
    }

    [Fact]
    public void A_proposed_FHP_puts_the_hand_there_so_an_FHP_that_misses_the_notes_costs_its_shifts()
    {
        var arrangement = Bass([(E, 5), (E, 7), (E, 5), (E, 7)]);
        var fits = Score(arrangement, [new ProposalAnchor(new FractionalPosition(0), 4, 4)]);
        var misses = Score(arrangement, [new ProposalAnchor(new FractionalPosition(0), 4, 4), new ProposalAnchor(new FractionalPosition(2), 8, 4)]);

        // The FHP on 8 moves the hand up four frets, and the 5 under it sends it back down three.
        Assert.Equal((0, 0), (fits.Shifts, fits.FretsMoved));
        Assert.Equal((2, 7), (misses.Shifts, misses.FretsMoved));
        Assert.True(fits.Score < misses.Score, $"fits {fits.Score}, misses {misses.Score}");
    }

    [Fact]
    public void Bass_mode_is_picked_for_a_bass_arrangement_and_can_be_turned_off()
    {
        var arrangement = Bass([(E, 10), (A, 6)]);

        Assert.True(Score(arrangement).Bass);
        Assert.False(Score(arrangement, bass: false).Bass);
        var guitar = new ChartProposalFixture();
        Assert.True(ChartPlayabilityScorer.Score(guitar.Arrangement, 0, guitar.Project.Beats, ChartProposalFixture.At(0), null,
            new PlayabilityCandidate(null, null), guitar.Fingering, bass: true).Bass);
    }

    private static PlayabilityScore Score(Arrangement arrangement, bool? bass = null) =>
        ChartPlayabilityScorer.Score(arrangement, 0, Beats, new FractionalPosition(0), null, new PlayabilityCandidate(null, null),
            new FingeringGenerationService(), bass);

    private static PlayabilityScore Score(Arrangement arrangement, IReadOnlyList<ProposalAnchor> anchors) =>
        ChartPlayabilityScorer.Score(arrangement, 0, Beats, new FractionalPosition(0), null, new PlayabilityCandidate(anchors, null),
            new FingeringGenerationService());

    private static Arrangement Bass((int String, int Fret)[] notes, (int Beat, int Fret)[]? anchors = null)
    {
        var level = new ChartLevel();
        for (var beat = 0; beat < notes.Length; beat++)
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(beat), StringIndex = notes[beat].String, Fret = notes[beat].Fret });
        foreach (var (beat, fret) in anchors ?? []) level.Anchors.Add(new FretAnchor(new FractionalPosition(beat), fret, 4));
        var arrangement = new Arrangement { Name = "Bass", ArrangementType = ArrangementType.Bass, Tuning = ["E", "A", "D", "G"] };
        arrangement.Levels.Add(level);
        return arrangement;
    }

    private static void Pick(Arrangement arrangement, int first, BassPickingType picking) => Pick(arrangement, first, -1, -1, -1, picking);

    private static void Pick(Arrangement arrangement, int first, int second, BassPickingType picking) =>
        Pick(arrangement, first, second, -1, -1, picking);

    private static void Pick(Arrangement arrangement, int a, int b, int c, int d, BassPickingType picking)
    {
        foreach (var index in new[] { a, b, c, d }.Where(i => i >= 0)) arrangement.Levels[0].Notes[index].BassPicking = picking;
    }
}
