namespace DotCharter.Services.Editing.Proposals;

/// <summary>A measure that is busy for the hand: where it starts, how often the hand moves in it, by how many frets, and how wide it opens.</summary>
public sealed record FingeringSpot(FractionalPosition At, int Shifts, int FretsMoved, int Stretch);

/// <summary>
///     What one phrase asks of the fretting hand: the lowest and highest fret played, the widest stretch (frets, and
///     where), how far past the generator's own limit the hand opens in all, the hand shifts (how many, the biggest in
///     frets and where), the busiest one or two measures, and <see cref="Score" />, which orders phrases (higher is harder).
/// </summary>
public sealed record PhraseFingering(
    string Name,
    FractionalPosition Start,
    FractionalPosition? End,
    int LowFret,
    int HighFret,
    int WidestStretch,
    FractionalPosition? WidestStretchAt,
    int OverStretch,
    int Shifts,
    int BiggestShift,
    FractionalPosition? BiggestShiftAt,
    double Score,
    IReadOnlyList<FingeringSpot> Busiest);

/// <summary>
///     The fingering summary per phrase for hunting a part's hard spots without reading it bar by bar. The hand is
///     measured with <see cref="ChartPlayabilityScorer" />'s own movement and stretch (the bass hand for a bass
///     arrangement), phrase by phrase and then measure by measure for the busiest spots. Reads only.
/// </summary>
public static class ChartFingeringSummary
{
    /// <summary>How many busiest measures a phrase names.</summary>
    public const int BusiestSpots = 2;

    /// <summary>The phrases of level <paramref name="levelIndex" /> that have a fretted sound, in chart order.</summary>
    public static IReadOnlyList<PhraseFingering> Read(Arrangement arrangement, int levelIndex, IList<BeatMarker> beats, bool? bass = null)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(beats);
        var level = arrangement.Levels[levelIndex];
        var asBass = bass ?? ArrangementInstrument.IsBassPart(arrangement);
        var phrases = arrangement.EventPoints.Where(e => e.Phrase.Length > 0).OrderBy(e => e.Position).ToList();
        var measures = MeasureStarts(beats);
        var rows = new List<PhraseFingering>();
        for (var i = 0; i < phrases.Count; i++)
        {
            var start = phrases[i].Position;
            FractionalPosition? end = i + 1 < phrases.Count ? phrases[i + 1].Position : null;
            if (Row(arrangement, level, asBass, phrases[i].Phrase, start, end, measures) is { } row) rows.Add(row);
        }

        return rows;
    }

    private static PhraseFingering? Row(Arrangement arrangement, ChartLevel level, bool bass, string name, FractionalPosition start,
        FractionalPosition? end, List<FractionalPosition> measures)
    {
        bool Inside(FractionalPosition p) => p >= start && (end is null || p < end);
        var frets = FrettedSounds(arrangement, level).Where(s => Inside(s.At)).Select(s => s.Fret).ToList();
        if (frets.Count == 0) return null;

        var (shifts, moved) = Movement(arrangement, level, start, Inside, bass);
        var (widest, widestAt, over) = ChartPlayabilityScorer.Stretch(arrangement, level, Inside);
        var (biggest, biggestAt) = BiggestShift(level, start, Inside);
        var score = moved + (ChartPlayabilityScorer.ShiftWeight * shifts) + (ChartPlayabilityScorer.OverStretchWeight * over);
        return new PhraseFingering(name, start, end, frets.Min(), frets.Max(), widest, widestAt, over, shifts, biggest, biggestAt, score,
            Busiest(arrangement, level, bass, start, end, measures));
    }

    private static List<FingeringSpot> Busiest(Arrangement arrangement, ChartLevel level, bool bass, FractionalPosition start,
        FractionalPosition? end, List<FractionalPosition> measures)
    {
        var spots = new List<(FingeringSpot Spot, double Score)>();
        for (var m = 0; m < measures.Count; m++)
        {
            var from = FractionalPosition.Max(measures[m], start);
            FractionalPosition? to = m + 1 < measures.Count ? measures[m + 1] : null;
            if (end is { } phraseEnd && (to is null || phraseEnd < to)) to = phraseEnd;
            if (to is { } t && t <= from) continue;

            bool Inside(FractionalPosition p) => p >= from && (to is null || p < to);
            var (shifts, moved) = Movement(arrangement, level, from, Inside, bass);
            var (widest, _, over) = ChartPlayabilityScorer.Stretch(arrangement, level, Inside);
            var score = moved + (ChartPlayabilityScorer.ShiftWeight * shifts) + (ChartPlayabilityScorer.OverStretchWeight * over);
            if (score > 0) spots.Add((new FingeringSpot(from, shifts, moved, widest), score));
        }

        return [.. spots.OrderByDescending(s => s.Score).ThenBy(s => s.Spot.At).Take(BusiestSpots).Select(s => s.Spot)];
    }

    private static (int Shifts, int Moved) Movement(Arrangement arrangement, ChartLevel level, FractionalPosition start,
        Func<FractionalPosition, bool> inside, bool bass) =>
        bass ? BassHandWalk.Movement(arrangement, level, start, inside) : ChartPlayabilityScorer.Movement(level, start, inside);

    // The largest single change of anchor fret from the one in force at the start through the phrase, and where the new anchor stands.
    private static (int Frets, FractionalPosition? At) BiggestShift(ChartLevel level, FractionalPosition start, Func<FractionalPosition, bool> inside)
    {
        var anchors = level.Anchors.Where(a => inside(a.Position)).OrderBy(a => a.Position).ToList();
        if (level.Anchors.Where(a => a.Position < start).MaxBy(a => a.Position) is { } before) anchors.Insert(0, before);
        var (biggest, at) = (0, (FractionalPosition?)null);
        for (var i = 1; i < anchors.Count; i++)
        {
            var moved = Math.Abs(anchors[i].Fret - anchors[i - 1].Fret);
            if (moved > biggest) (biggest, at) = (moved, anchors[i].Position);
        }

        return (biggest, at);
    }

    // Every fretted sound: a note above the capo, or a grip's fretted string, with where it starts.
    private static IEnumerable<(FractionalPosition At, int Fret)> FrettedSounds(Arrangement arrangement, ChartLevel level)
    {
        var templates = arrangement.ChordTemplates.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        return level.Notes.Where(n => n.Fret > arrangement.Capo).Select(n => (n.Position, n.Fret))
            .Concat(level.Chords.Where(c => templates.ContainsKey(c.TemplateId))
                .SelectMany(c => templates[c.TemplateId].Frets.Values.Where(f => f > arrangement.Capo).Select(f => (c.Position, f))));
    }

    private static List<FractionalPosition> MeasureStarts(IList<BeatMarker> beats)
    {
        var starts = new List<FractionalPosition>();
        for (var i = 0; i < beats.Count; i++)
        {
            if (beats[i].IsMeasure) starts.Add(new FractionalPosition(i));
        }

        if (starts.Count == 0 || starts[0].BeatId > 0) starts.Insert(0, new FractionalPosition(0));
        return starts;
    }
}
