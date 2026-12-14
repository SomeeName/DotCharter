using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     One stretch of whole measures (1-based, inclusive) of one level that a proposal changes: the stretch the before and after
///     pictures show. <see cref="Truncated" /> is set when the stretch was longer than <see cref="ChartTouchedMeasures.MaxMeasuresPerRegion" />
///     and only its start is kept.
/// </summary>
public sealed record ChartTouchedRegion(int ArrangementIndex, string ArrangementName, int LevelIndex, int FirstMeasure, int LastMeasure, bool Truncated);

/// <summary>
///     Finds the measures a proposal touches by comparing the chart before it with a copy after it ran: a measure is touched when
///     its notes, chords, anchors, hand shapes, hand mutes, chord templates, events, phrases or beat shape differ. Pure; it
///     changes neither project. Measures are counted by the beat map's measure lines, as the timeline and the MCP read tools
///     count them.
/// </summary>
public static class ChartTouchedMeasures
{
    /// <summary>The most regions one proposal gets pictures of.</summary>
    public const int MaxRegions = 4;

    /// <summary>The most measures one region draws.</summary>
    public const int MaxMeasuresPerRegion = 4;

    private static readonly JsonSerializerOptions Json = new() { ReferenceHandler = ReferenceHandler.IgnoreCycles };

    /// <summary>
    ///     The touched stretches, at most <see cref="MaxRegions" />, in arrangement order and measure order. Each arrangement
    ///     (matched by index and name) shows the level the proposal named when that level changed, otherwise the highest level
    ///     that did. An arrangement only one side has is left out.
    /// </summary>
    public static IReadOnlyList<ChartTouchedRegion> Of(ChartProject before, ChartProject after, int preferredLevel, out int touchedMeasures)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var regions = new List<ChartTouchedRegion>();
        touchedMeasures = 0;
        var gridBefore = GridSignatures(before.Beats);
        var gridAfter = GridSignatures(after.Beats);
        var count = Math.Max(gridBefore.Count, gridAfter.Count);
        var gridDiff = Differing(gridBefore, gridAfter, count);
        var startsBefore = Starts(before.Beats);
        var startsAfter = Starts(after.Beats);
        for (var a = 0; a < Math.Min(before.Arrangements.Count, after.Arrangements.Count); a++)
        {
            var was = before.Arrangements[a];
            var now = after.Arrangements[a];
            if (!string.Equals(was.Name, now.Name, StringComparison.Ordinal)) continue;
            var arrangementDiff = Differing(ArrangementSignatures(was, startsBefore), ArrangementSignatures(now, startsAfter), count);
            arrangementDiff.UnionWith(gridDiff);
            var levels = Math.Min(was.Levels.Count, now.Levels.Count);
            var byLevel = new List<SortedSet<int>>();
            for (var l = 0; l < levels; l++)
            {
                var diff = Differing(LevelSignatures(was, was.Levels[l], startsBefore), LevelSignatures(now, now.Levels[l], startsAfter), count);
                diff.UnionWith(arrangementDiff);
                byLevel.Add(diff);
            }

            var level = Math.Clamp(preferredLevel, 0, Math.Max(0, levels - 1));
            if (levels > 0 && byLevel[level].Count == 0)
            {
                for (var l = levels - 1; l >= 0; l--)
                {
                    if (byLevel[l].Count == 0) continue;
                    level = l;
                    break;
                }
            }

            var touched = levels == 0 ? arrangementDiff : byLevel[level];
            touchedMeasures += touched.Count;
            foreach (var (first, last) in Runs(touched))
            {
                var capped = last - first + 1 > MaxMeasuresPerRegion;
                regions.Add(new ChartTouchedRegion(a, was.Name, level, first, capped ? first + MaxMeasuresPerRegion - 1 : last, capped));
            }
        }

        return regions.Count > MaxRegions ? regions.Take(MaxRegions).ToList() : regions;
    }

    private static IEnumerable<(int First, int Last)> Runs(SortedSet<int> measures)
    {
        int? first = null, last = null;
        foreach (var m in measures)
        {
            if (first is not null && m == last + 1)
            {
                last = m;
                continue;
            }

            if (first is not null) yield return (first.Value, last!.Value);
            first = last = m;
        }

        if (first is not null) yield return (first.Value, last!.Value);
    }

    private static SortedSet<int> Differing(IReadOnlyList<string> was, IReadOnlyList<string> now, int count)
    {
        var found = new SortedSet<int>();
        for (var m = 0; m < count; m++)
        {
            var a = m < was.Count ? was[m] : "";
            var b = m < now.Count ? now[m] : "";
            if (!string.Equals(a, b, StringComparison.Ordinal)) found.Add(m + 1);
        }

        return found;
    }

    private static SortedSet<int> Differing(Dictionary<int, List<string>> was, Dictionary<int, List<string>> now, int count)
    {
        var found = new SortedSet<int>();
        foreach (var m in was.Keys.Concat(now.Keys).Distinct())
        {
            if (m < 1 || m > count) continue;
            if (!Same(was.GetValueOrDefault(m), now.GetValueOrDefault(m))) found.Add(m);
        }

        return found;
    }

    // Sorted, so an item put back at another place in its list is not a change.
    private static bool Same(List<string>? a, List<string>? b) =>
        (a ?? []).Order(StringComparer.Ordinal).SequenceEqual((b ?? []).Order(StringComparer.Ordinal), StringComparer.Ordinal);

    private static List<int> Starts(IList<BeatMarker> beats)
    {
        var starts = new List<int>();
        for (var i = 0; i < beats.Count; i++)
        {
            if (beats[i].IsMeasure) starts.Add(i);
        }

        if (starts.Count == 0 || starts[0] > 0) starts.Insert(0, 0);
        return starts;
    }

    // The 1-based measure a beat falls in.
    private static int MeasureOf(List<int> starts, FractionalPosition position)
    {
        var index = starts.BinarySearch(position.BeatId);
        if (index < 0) index = Math.Max(0, ~index - 1);
        return index + 1;
    }

    // The beat shape of each measure; times are left out so a tempo change does not mark every later bar.
    private static List<string> GridSignatures(IList<BeatMarker> beats)
    {
        var starts = Starts(beats);
        var signatures = new List<string>();
        for (var m = 0; m < starts.Count && beats.Count > 0; m++)
        {
            var end = m + 1 < starts.Count ? starts[m + 1] : beats.Count;
            var text = new StringBuilder();
            for (var i = starts[m]; i < end; i++)
            {
                var b = beats[i];
                text.Append(b.BeatsInMeasure).Append(',').Append(b.NoteDenominator).Append(',').Append(b.Bpm).Append(',').Append(b.IsAnchor).Append(';');
            }

            signatures.Add(text.ToString());
        }

        return signatures;
    }

    private static Dictionary<int, List<string>> ArrangementSignatures(Arrangement arrangement, List<int> starts)
    {
        var map = new Dictionary<int, List<string>>();
        foreach (var e in arrangement.EventPoints) Add(map, MeasureOf(starts, e.Position), "e" + Serialize(e));
        foreach (var p in arrangement.PhraseIterations) Add(map, MeasureOf(starts, p.Position), "p" + Serialize(p));
        return map;
    }

    private static Dictionary<int, List<string>> LevelSignatures(Arrangement arrangement, ChartLevel level, List<int> starts)
    {
        var map = new Dictionary<int, List<string>>();
        var templates = arrangement.ChordTemplates.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());

        void Template(int measure, int id)
        {
            if (templates.TryGetValue(id, out var template)) Add(map, measure, "t" + Serialize(template));
        }

        foreach (var n in level.Notes) Add(map, MeasureOf(starts, n.Position), "n" + Serialize(n));
        foreach (var c in level.Chords)
        {
            var m = MeasureOf(starts, c.Position);
            Add(map, m, "c" + Serialize(c));
            Template(m, c.TemplateId);
        }

        foreach (var a in level.Anchors) Add(map, MeasureOf(starts, a.Position), "a" + Serialize(a));
        foreach (var h in level.HandShapes)
        {
            var m = MeasureOf(starts, h.Position);
            Add(map, m, "h" + Serialize(h));
            Template(m, h.TemplateId);
        }

        foreach (var x in level.FretHandMutes) Add(map, MeasureOf(starts, x.Position), "m" + Serialize(x));
        return map;
    }

    private static void Add(Dictionary<int, List<string>> map, int measure, string signature)
    {
        if (!map.TryGetValue(measure, out var list)) map[measure] = list = [];
        list.Add(signature);
    }

    private static string Serialize<T>(T item) => JsonSerializer.Serialize(item, Json);
}
