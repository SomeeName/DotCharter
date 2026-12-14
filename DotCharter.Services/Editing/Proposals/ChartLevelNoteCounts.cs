namespace DotCharter.Services.Editing.Proposals;

/// <summary>What is wrong with how one level steps up from the level below it in a phrase.</summary>
public enum LevelJumpKind
{
    /// <summary>An ordinary step.</summary>
    None,

    /// <summary>The level adds more than half of the top level's sounds in one step.</summary>
    BigJump,

    /// <summary>The level adds nothing to the one below although a later level still adds sounds.</summary>
    AddsNothing
}

/// <summary>One level of one phrase: its notes, its chords, how many sounds it adds over the level below, and the verdict on that step.</summary>
public sealed record LevelNoteCount(int Level, int Notes, int Chords, int Added, LevelJumpKind Jump)
{
    /// <summary>Notes and chords together.</summary>
    public int Total => Notes + Chords;
}

/// <summary>A phrase with its counts for every level, lowest level first.</summary>
public sealed record PhraseLevelCounts(string Name, FractionalPosition Start, FractionalPosition? End, IReadOnlyList<LevelNoteCount> Levels)
{
    /// <summary>Whether any level of the phrase has an uneven step.</summary>
    public bool HasUnevenJump => Levels.Any(l => l.Jump != LevelJumpKind.None);
}

/// <summary>
///     The note and chord counts per difficulty level and phrase, for checking generated levels without opening each
///     one. A step up (not the lowest level) is marked <see cref="LevelJumpKind.BigJump" /> when it adds more than half of the
///     top level's sounds, and <see cref="LevelJumpKind.AddsNothing" /> when it adds none while a higher level still does. A
///     phrase whose top level has fewer than <see cref="MinSoundsForJump" /> sounds is never marked: too small to be uneven. Reads only.
/// </summary>
public static class ChartLevelNoteCounts
{
    /// <summary>The fewest sounds the top level needs in a phrase before a jump can be marked.</summary>
    public const int MinSoundsForJump = 4;

    /// <summary>The phrases of <paramref name="arrangement" /> in chart order, each with every level's counts.</summary>
    public static IReadOnlyList<PhraseLevelCounts> Read(Arrangement arrangement)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        var phrases = arrangement.EventPoints.Where(e => e.Phrase.Length > 0).OrderBy(e => e.Position).ToList();
        var rows = new List<PhraseLevelCounts>();
        for (var i = 0; i < phrases.Count; i++)
        {
            var start = phrases[i].Position;
            FractionalPosition? end = i + 1 < phrases.Count ? phrases[i + 1].Position : null;
            rows.Add(new PhraseLevelCounts(phrases[i].Phrase, start, end, Levels(arrangement, start, end)));
        }

        return rows;
    }

    private static List<LevelNoteCount> Levels(Arrangement arrangement, FractionalPosition start, FractionalPosition? end)
    {
        bool Inside(FractionalPosition p) => p >= start && (end is null || p < end);
        var counts = arrangement.Levels.Select(l => (Notes: l.Notes.Count(n => Inside(n.Position)), Chords: l.Chords.Count(c => Inside(c.Position)))).ToList();
        var totals = counts.Select(c => c.Notes + c.Chords).ToList();
        var top = totals.Count == 0 ? 0 : totals.Max();
        var rows = new List<LevelNoteCount>();
        for (var level = 0; level < counts.Count; level++)
        {
            var added = level == 0 ? totals[0] : totals[level] - totals[level - 1];
            rows.Add(new LevelNoteCount(level, counts[level].Notes, counts[level].Chords, added, level == 0 ? LevelJumpKind.None : Judge(totals, level, added, top)));
        }

        return rows;
    }

    private static LevelJumpKind Judge(List<int> totals, int level, int added, int top)
    {
        if (top < MinSoundsForJump) return LevelJumpKind.None;
        if (added * 2 > top) return LevelJumpKind.BigJump;
        return added == 0 && totals[level] < top ? LevelJumpKind.AddsNothing : LevelJumpKind.None;
    }
}
