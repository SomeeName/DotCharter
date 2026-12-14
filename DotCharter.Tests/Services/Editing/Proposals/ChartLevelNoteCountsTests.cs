using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>Note and chord counts per level and phrase, over the fixture's two phrases (intro: 8 notes and 4 chords, verse: 4 notes and 4 chords).</summary>
public sealed class ChartLevelNoteCountsTests
{
    private const int VerseStart = 16;

    /// <summary>One level per pair: the first <c>intro</c> and the first <c>verse</c> sounds (by position) of the full chart.</summary>
    internal static ChartProposalFixture WithLevels(params (int Intro, int Verse)[] keeps)
    {
        var f = new ChartProposalFixture();
        var full = f.Level;
        f.Arrangement.Levels.Clear();
        foreach (var (intro, verse) in keeps)
        {
            var level = new ChartLevel();
            Keep(full, level, p => p.BeatId < VerseStart, intro);
            Keep(full, level, p => p.BeatId >= VerseStart, verse);
            f.Arrangement.Levels.Add(level);
        }

        return f;
    }

    private static void Keep(ChartLevel full, ChartLevel into, Func<FractionalPosition, bool> inPhrase, int count)
    {
        var sounds = full.Notes.Where(n => inPhrase(n.Position)).Select(n => (n.Position, (object)n))
            .Concat(full.Chords.Where(c => inPhrase(c.Position)).Select(c => (c.Position, (object)c))).OrderBy(s => s.Position).Take(count);
        foreach (var (_, sound) in sounds)
        {
            if (sound is GuitarNote note) into.Notes.Add(note);
            else into.Chords.Add((Chord)sound);
        }
    }

    [Fact]
    public void ALevelThatSkipsAPhrasesNotes_GetsTheJumpMarked_AndTheEmptyStepBefore()
    {
        var f = WithLevels((1, 2), (1, 5), (12, 8));

        var intro = ChartLevelNoteCounts.Read(f.Arrangement)[0];

        Assert.Equal([LevelJumpKind.None, LevelJumpKind.AddsNothing, LevelJumpKind.BigJump], intro.Levels.Select(l => l.Jump));
        Assert.Equal(11, intro.Levels[2].Added);
        Assert.True(intro.HasUnevenJump);
    }

    [Fact]
    public void AnEvenRamp_IsNotMarked()
    {
        var f = WithLevels((3, 2), (6, 4), (9, 6), (12, 8));

        var rows = ChartLevelNoteCounts.Read(f.Arrangement);

        Assert.All(rows.SelectMany(r => r.Levels), l => Assert.Equal(LevelJumpKind.None, l.Jump));
        Assert.DoesNotContain(rows, r => r.HasUnevenJump);
    }

    [Fact]
    public void Counts_MatchTheChartByHand()
    {
        var f = WithLevels((3, 2), (6, 4), (9, 6), (12, 8));

        var rows = ChartLevelNoteCounts.Read(f.Arrangement);

        Assert.Equal(["intro", "verse"], rows.Select(r => r.Name));
        Assert.Equal([(3, 0), (6, 0), (8, 1), (8, 4)], rows[0].Levels.Select(l => (l.Notes, l.Chords)));
        Assert.Equal([3, 3, 3, 3], rows[0].Levels.Select(l => l.Added));
        Assert.Equal([(0, 2), (2, 2), (4, 2), (4, 4)], rows[1].Levels.Select(l => (l.Notes, l.Chords)));
        Assert.Equal(At(0), rows[0].Start);
        Assert.Equal(At(16), rows[0].End);
        Assert.Null(rows[1].End);
    }
}
