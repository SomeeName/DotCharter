using DotCharter.Services.Library;

namespace DotCharter.Services.Export;

/// <summary>
///     "Hardest level only" for the DTRS XML folder and the DLC Builder project: an export's copy of
///     an arrangement is reduced to one level that holds every note, each phrase from its own hardest
///     level. It is the editor's "Merge all difficulty levels into one"
///     (<see cref="LibraryLevelImport.SquashToHardest" />); the project keeps its levels.
/// </summary>
internal static class HardestLevelCopy
{
    /// <summary>Reduces <paramref name="copy" /> in place. <paramref name="source" /> is the chart's own
    /// arrangement and is only read. A vocal arrangement and a chart with one level stay as they are.</summary>
    public static void Reduce(Arrangement source, Arrangement copy)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(copy);
        if (copy.ArrangementType == ArrangementType.Vocal) return;
        if (!LibraryLevelImport.SquashToHardest(copy)) return;
        ClearLinksThatLostTheirLanding(source, copy.Levels.Single());
    }

    /// <summary>
    ///     The merge keeps a link that still has a later note on its string, for the charter to
    ///     judge. Nobody looks at an export's copy, so a link that met its note in its own level and
    ///     meets nothing in the merged one is cleared here. A link that was already broken in the
    ///     chart stays, and the chart's checks report it.
    /// </summary>
    private static void ClearLinksThatLostTheirLanding(Arrangement source, ChartLevel merged)
    {
        var landings = Onsets(merged);
        var landed = new HashSet<(int String, FractionalPosition Start, FractionalPosition End)>();
        foreach (var level in source.Levels)
        {
            var onsets = Onsets(level);
            landed.UnionWith(Links(level).Where(link => onsets.Contains((link.String, link.End)))
                .Select(link => (link.String, link.Start, link.End)));
        }

        foreach (var link in Links(merged).ToList())
        {
            if (!landings.Contains((link.String, link.End)) && landed.Contains((link.String, link.Start, link.End)))
                link.Clear();
        }
    }

    private static HashSet<(int String, FractionalPosition Position)> Onsets(ChartLevel level) =>
        [.. level.Notes.Select(n => (n.StringIndex, n.Position)),
         .. level.Chords.SelectMany(c => c.ChordNotes.Select(n => (n.StringIndex, c.Position)))];

    private static IEnumerable<(int String, FractionalPosition Start, FractionalPosition End, Action Clear)> Links(ChartLevel level) =>
        level.Notes.Where(n => n.LinkNext)
            .Select(n => (n.StringIndex, n.Position, n.Position + n.Sustain, (Action)(() => n.LinkNext = false)))
            .Concat(level.Chords.SelectMany(c => c.ChordNotes.Where(n => n.LinkNext)
                .Select(n => (n.StringIndex, c.Position, c.Position + n.Sustain, (Action)(() => n.LinkNext = false)))));
}
