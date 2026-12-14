namespace DotCharter.Services.Editing.Structure;

/// <summary>
///     The two extras the copy-structure step can ask for after the merge: phrases that play nothing named
///     <c>noguitar</c>, and the FHP anchor in force restated at each phrase start that plays something.
/// </summary>
internal static class StructureCopyExtras
{
    /// <summary>The name Rocksmith charts give a phrase with no notes.</summary>
    public const string NoGuitar = "noguitar";

    /// <summary>
    ///     Names every phrase of <paramref name="arrangement" /> with no note or chord on any level <c>noguitar</c>, in its
    ///     marker and its phrase iteration. COUNT, END and phrases already called noguitar keep their names. Returns how
    ///     many phrases it renamed.
    /// </summary>
    public static int NameEmptyPhrases(Arrangement arrangement)
    {
        var renamed = 0;
        foreach (var (start, end, name) in Spans(arrangement))
        {
            if (Keeps(name) || arrangement.Levels.Any(l => Plays(l, start, end))) continue;
            var marker = arrangement.EventPoints.FirstOrDefault(e => e.Position == start && !string.IsNullOrWhiteSpace(e.Phrase));
            marker?.Phrase = NoGuitar;
            StructureMarkerMerge.UpdateIterationPhrase(arrangement, marker ?? new EventPoint { Position = start, Phrase = NoGuitar });
            renamed++;
        }

        return renamed;
    }

    /// <summary>
    ///     The anchors to add so each phrase start of <paramref name="arrangement" /> that plays something on a level has an
    ///     anchor there: a copy of the one in force just before it. Levels with no anchor before a phrase get none there.
    /// </summary>
    public static Dictionary<ChartLevel, List<FretAnchor>> RestatedAnchors(Arrangement arrangement)
    {
        var added = new Dictionary<ChartLevel, List<FretAnchor>>();
        var spans = Spans(arrangement);
        foreach (var level in arrangement.Levels)
        {
            var anchors = level.Anchors.OrderBy(a => a.Position).ToList();
            foreach (var (start, end, _) in spans)
            {
                if (anchors.Any(a => a.Position == start) || !Plays(level, start, end)) continue;
                if (anchors.LastOrDefault(a => a.Position < start) is not { } inForce) continue;
                if (!added.TryGetValue(level, out var list)) added[level] = list = [];
                list.Add(new FretAnchor(start, inForce.Fret, inForce.Width));
            }
        }

        return added;
    }

    // Each phrase's start, the next phrase's start (the open end for the last) and its name.
    private static List<(FractionalPosition Start, FractionalPosition? End, string Name)> Spans(Arrangement arrangement)
    {
        var markers = PhraseMarkers.All(arrangement);
        return [.. markers.Select((m, i) => (m.Position, i + 1 < markers.Count ? markers[i + 1].Position : (FractionalPosition?)null, m.Name))];
    }

    private static bool Keeps(string name) =>
        string.Equals(name, "COUNT", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "END", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith(NoGuitar, StringComparison.OrdinalIgnoreCase);

    private static bool Plays(ChartLevel level, FractionalPosition start, FractionalPosition? end) =>
        level.Notes.Any(n => In(n.Position, start, end)) || level.Chords.Any(c => In(c.Position, start, end));

    private static bool In(FractionalPosition at, FractionalPosition start, FractionalPosition? end) => at >= start && (end is not { } e || at < e);
}
