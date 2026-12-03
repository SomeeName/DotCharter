using DotCharter.Services.State;

namespace DotCharter.Services.Export.Rocksmith;

/// <summary>
///     Rocksmith's dynamic-difficulty ladder, phrase by phrase: the one place
///     that converts between the FILE shape of it and the CHART shape.
///     <para>
///         <b>The file shape is sparse.</b> In an RS2014 XML or SNG, level N
///         carries only the phrases whose <c>maxDifficulty</c> reaches N; a
///         phrase with max 5 has nothing at all in level 10, and the game plays
///         its level 5 there. Measured on the EOF dynamic-difficulty exports in
///         <c>TestData/EOF</c> (four arrangements, 23–29 levels): not one note,
///         chord, anchor or hand shape sits in a level above its phrase's max,
///         and the TOP level of a 29-level Lead holds one phrase of 32.
///     </para>
///     <para>
///         <b>The chart shape is dense: every <see cref="ChartLevel" /> is the
///         whole song at that difficulty</b>, so the hardest level IS the whole
///         song at its hardest. Everything downstream already reads it that way:
///         <c>ProjectState</c> opens the editor on the hardest level, Play Mode
///         draws <c>ChartLevels.Hardest</c>, Live Play without dynamic difficulty judges
///         one level whole, <c>LevelGenerationService</c> writes dense levels and
///         reads the hardest one as its source, and the difficulty estimator rates
///         it. Kept sparse, an imported official chart opened on a skeleton.
///     </para>
///     <para>
///         <see cref="FillInheritedPhrases(Arrangement)" /> turns the file shape into the chart
///         shape on IMPORT (both readers, so the RS-XML and the psarc paths
///         agree); <see cref="ForExport(Arrangement)" /> turns it back on EXPORT (both
///         writers), so an imported chart re-exports with the ladder it came
///         with instead of every phrase raised to the top.
///     </para>
/// </summary>
public static class RsLevelLadder
{
    /// <summary>One import's clone budget, including nested chord notes and bends.</summary>
    internal const int MaxClonedEntities = 1_000_000;
    private const int MaxBucketCells = 1_000_000;

    /// <summary>
    ///     Fills every level above the one a phrase is really played from
    ///     (<see cref="PlayedMaxima" />: its
    ///     <see cref="PhraseInfo.MaxDifficulty" />, or higher when that is falsely low)
    ///     with CLONES of that phrase's content there (the highest
    ///     existing level at or below it) — what the game plays there. A level
    ///     that already has a note or chord inside the phrase is left alone, so no level
    ///     mixes two difficulties; so is any other kind it already has there, and
    ///     running this on a dense chart changes nothing. The stored max is not changed.
    ///     A phrase without a
    ///     <see cref="PhraseInfo" /> is treated as fully levelled (the
    ///     convention <c>LiveNoteMatcher</c> and <c>LevelSquashService</c> share).
    ///     Clones, never shared references: the editor mutates sounds in place.
    /// </summary>
    /// <returns>How many elements were cloned in.</returns>
    public static int FillInheritedPhrases(Arrangement arrangement)
        => FillInheritedPhrases(arrangement, MaxClonedEntities);

    internal static int FillInheritedPhrases(Arrangement arrangement, int maxClonedEntities)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        var ladder = Prepare(arrangement);
        if (ladder == null) return 0;

        // Both are read before the first clone goes in: the clones would count as content.
        var sounds = ladder.SoundCounts();
        var sources = FillSources(ladder, sounds);
        var touched = new HashSet<ChartLevel>(ReferenceEqualityComparer.Instance);
        var budget = new CloneBudget(maxClonedEntities);
        var copied = 0;
        copied += ladder.Fill(sources, sounds, static l => l.Notes, static n => n.Position, static n => n.Clone(),
            static n => 1L + n.BendValues.Count, touched, budget);
        copied += ladder.Fill(sources, sounds, static l => l.Chords, static c => c.Position, static c => c.Clone(),
            static c => 1L + c.ChordNotes.Sum(n => 1L + n.BendValues.Count), touched, budget);
        copied += ladder.Fill(sources, sounds, static l => l.Anchors, static a => a.Position, static a => a.Clone(),
            static _ => 1, touched, budget);
        copied += ladder.Fill(sources, sounds, static l => l.HandShapes, static h => h.Position, static h => h.Clone(),
            static _ => 1, touched, budget);
        copied += ladder.Fill(sources, sounds, static l => l.FretHandMutes, static m => m.Position,
            static m => new FretHandMute(m.Position), static _ => 1, touched, budget);

        foreach (var level in touched)
        {
            SortByPosition(level.Notes, static n => n.Position);
            SortByPosition(level.Chords, static c => c.Position);
            SortByPosition(level.Anchors, static a => a.Position);
            SortByPosition(level.HandShapes, static h => h.Position);
            SortByPosition(level.FretHandMutes, static m => m.Position);
        }

        return copied;
    }

    /// <summary>Per span: the index of the level to fill from, -1 for none. A span that is silent
    /// at its played level has only hand positions and the like, and those come from its stored level.</summary>
    private static int[] FillSources(Ladder ladder, int[][] sounds)
    {
        var played = SpanPlayedMaxima(ladder, sounds);
        return [.. ladder.AuthoredMax.Select((authored, span) =>
        {
            if (authored < 0) return -1;
            var source = ladder.LevelAt(played[span]);
            return source >= 0 && sounds[source][span] > 0 ? source : ladder.LevelAt(authored);
        })];
    }

    private sealed class CloneBudget(int remaining)
    {
        private long _remaining = remaining;

        public void Reserve(long entities)
        {
            if (entities > _remaining)
                throw new InvalidDataException("Inherited difficulty levels exceed the entity budget.");
            _remaining -= entities;
        }
    }

    /// <summary>
    ///     The levels a Rocksmith writer emits, in the arrangement's own level
    ///     order, and the max difficulty each phrase ships with.
    ///     <para>
    ///         A phrase's shipped max is its authored max RAISED to the highest
    ///         level whose content inside the phrase is non-empty AND differs from
    ///         the level below — i.e. content a charter actually edited up there.
    ///         Everything in a level above the shipped max is, by construction, a
    ///         copy of the level below and is left out, which restores the file
    ///         shape. Equality is <see cref="ChartActionStateComparer" />'s, the
    ///         comparer the undo system already keeps in step with every field
    ///         (<c>ChartActionFieldCoverageTests</c>).
    ///     </para>
    ///     <para>
    ///         Only ever drops a level's copy of the level below, and only above
    ///         a phrase's max, so a sparse chart (an EOF import, an older project)
    ///         and an app-generated ladder (every max at the top) export exactly as
    ///         before.
    ///     </para>
    /// </summary>
    public static RsLevelLadderExport ForExport(Arrangement arrangement) => ForExport(arrangement, null);

    /// <summary>
    ///     <see cref="ForExport(Arrangement)" /> cut along the export's resolved iteration
    ///     table (<see cref="RsPhraseExportData" />) instead of the chart's marker positions,
    ///     so a level drops exactly the content the files assign to a phrase above its max.
    /// </summary>
    internal static RsLevelLadderExport ForExport(Arrangement arrangement, RsLadderSpans? spans)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        var ladder = Prepare(arrangement, spans);
        if (ladder == null) return new RsLevelLadderExport(arrangement.Levels.ToList(), new Dictionary<string, int>());

        var shipped = NameMaxima(ladder, SpanMaxima(ladder));

        // Which spans each level must leave out: every span above its phrase's
        // shipped max.
        var substitutes = new Dictionary<ChartLevel, ChartLevel>(ReferenceEqualityComparer.Instance);
        foreach (var level in ladder.Levels)
        {
            if (WithoutSpansAbove(ladder, level, shipped) is { } kept) substitutes[level] = kept;
        }

        var levels = arrangement.Levels.Select(l => substitutes.GetValueOrDefault(l, l)).ToList();
        return new RsLevelLadderExport(levels, shipped);
    }

    /// <summary>
    ///     The highest level each phrase iteration is really played from: what merging levels, live
    ///     play and the EOF import read. It is the stored max raised by the content, as
    ///     <see cref="ForExport(Arrangement)" /> does, and never lowered. One limit is added: a
    ///     raised level with fewer notes and chords in the phrase than the stored level is a
    ///     leftover, and the stored level stays. Repeats of a name share the highest of their
    ///     maxima, unless a repeat would lose sounds there. The top level for a phrase stored at
    ///     the top or without a <see cref="PhraseInfo" />.
    /// </summary>
    /// <param name="arrangement">The chart; only read.</param>
    /// <param name="markers">The phrase starts to cut along, in order.</param>
    internal static int[] PlayedMaxima(Arrangement arrangement, List<PhraseMarkers.PhraseMarker> markers)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        var ladder = Prepare(arrangement, MarkerSpans(markers));
        return ladder == null ? TopForAll(arrangement, markers.Count) : SpanPlayedMaxima(ladder, ladder.SoundCounts());
    }

    private static int[] SpanPlayedMaxima(Ladder ladder, int[][] sounds)
    {
        var own = SpanMaxima(ladder, soundsOnly: true);
        for (var span = 0; span < own.Length; span++)
        {
            var authored = ladder.AuthoredMax[span];
            if (authored >= 0 && Sounds(own[span], span) < Sounds(authored, span)) own[span] = authored;
        }

        var shared = NameMaxima(ladder, own);
        return [.. own.Select((max, span) =>
            ladder.AuthoredMax[span] >= 0 && shared[ladder.Names[span]] is var all && Sounds(all, span) >= Sounds(max, span)
                ? all
                : max)];

        int Sounds(int difficulty, int span)
        {
            var level = ladder.LevelAt(difficulty);
            return level < 0 ? 0 : sounds[level][span];
        }
    }

    private static int[] TopForAll(Arrangement arrangement, int count)
    {
        var top = arrangement.Levels.Count == 0 ? 0 : arrangement.Levels.Max(l => l.DifficultyIndex);
        return Enumerable.Repeat(top, count).ToArray();
    }

    /// <summary>One max per phrase NAME: a phrase repeats, and one max covers every
    /// iteration of it, so the raise is the highest over all of them.</summary>
    private static Dictionary<string, int> NameMaxima(Ladder ladder, int[] spanMax)
    {
        var maxima = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var span = 0; span < ladder.Names.Count; span++)
        {
            if (ladder.AuthoredMax[span] < 0) continue;
            var name = ladder.Names[span];
            maxima[name] = maxima.TryGetValue(name, out var earlier) ? Math.Max(earlier, spanMax[span]) : spanMax[span];
        }

        return maxima;
    }

    /// <summary>
    ///     The max difficulty of every span on its own, before the per-name fold
    ///     <see cref="ForExport(Arrangement)" /> ships: the authored max raised to the highest
    ///     level whose content inside the span is non-empty and differs from the level below,
    ///     the top level for a fully levelled span. What the dynamic-difficulty check reads, so
    ///     the check and the export cannot disagree. Needs two or more levels.
    /// </summary>
    internal static int[] IterationMaxima(Arrangement arrangement, RsLadderSpans spans)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        var ladder = Prepare(arrangement, spans);
        return ladder == null ? TopForAll(arrangement, spans.Names.Count) : SpanMaxima(ladder);
    }

    /// <summary>Per span: the authored max raised to the highest level holding edited
    /// content there (the whole span compared: notes, chords, anchors, hand shapes, mutes);
    /// the top level for a fully levelled span. With <paramref name="soundsOnly" /> a level
    /// without a note or chord there cannot raise it: in a sparse ladder the next phrase's
    /// hand position can start early.</summary>
    private static int[] SpanMaxima(Ladder ladder, bool soundsOnly = false)
    {
        var notes = ladder.Buckets(static l => l.Notes, static n => n.Position);
        var chords = ladder.Buckets(static l => l.Chords, static c => c.Position);
        var anchors = ladder.Buckets(static l => l.Anchors, static a => a.Position);
        var handShapes = ladder.Buckets(static l => l.HandShapes, static h => h.Position);
        var mutes = ladder.Buckets(static l => l.FretHandMutes, static m => m.Position);

        var result = new int[ladder.Names.Count];
        for (var span = 0; span < result.Length; span++)
        {
            var authored = ladder.AuthoredMax[span];
            if (authored < 0)
            {
                result[span] = ladder.Levels[^1].DifficultyIndex;
                continue;
            }

            var max = authored;
            for (var j = ladder.Levels.Count - 1; j > 0 && ladder.Levels[j].DifficultyIndex > authored; j--)
            {
                var silent = IsEmpty(notes[j][span]) && IsEmpty(chords[j][span]);
                var empty = silent && (soundsOnly || (IsEmpty(anchors[j][span]) &&
                                                      IsEmpty(handShapes[j][span]) && IsEmpty(mutes[j][span])));
                if (empty) continue;

                var same = Same(notes[j][span], notes[j - 1][span], ChartActionStateComparer.GuitarNotesEqual) &&
                           Same(chords[j][span], chords[j - 1][span], ChartActionStateComparer.ChordsEqual) &&
                           Same(anchors[j][span], anchors[j - 1][span], ChartActionStateComparer.AnchorsEqual) &&
                           Same(handShapes[j][span], handShapes[j - 1][span], ChartActionStateComparer.HandShapesEqual) &&
                           Same(mutes[j][span], mutes[j - 1][span], static (a, b) => a.Position == b.Position);
                if (same) continue;

                max = ladder.Levels[j].DifficultyIndex;
                break;
            }

            result[span] = max;
        }

        return result;
    }

    /// <summary>The level without every span above its phrase's shipped max; null when
    /// it loses nothing (a sparse chart's level is written as itself).</summary>
    private static ChartLevel? WithoutSpansAbove(Ladder ladder, ChartLevel level, Dictionary<string, int> shipped)
    {
        var drop = new bool[ladder.Names.Count];
        var any = false;
        for (var span = 0; span < ladder.Names.Count; span++)
        {
            if (ladder.AuthoredMax[span] < 0) continue;
            if (shipped[ladder.Names[span]] >= level.DifficultyIndex) continue;
            drop[span] = true;
            any = true;
        }

        if (!any) return null;
        var kept = new ChartLevel
        {
            DifficultyIndex = level.DifficultyIndex,
            Notes = [.. ladder.Keep(level.Notes, static n => n.Position, drop)],
            Chords = [.. ladder.Keep(level.Chords, static c => c.Position, drop)],
            Anchors = [.. ladder.Keep(level.Anchors, static a => a.Position, drop)],
            HandShapes = [.. ladder.Keep(level.HandShapes, static h => h.Position, drop)],
            FretHandMutes = [.. ladder.Keep(level.FretHandMutes, static m => m.Position, drop)]
        };

        var lostSomething = kept.Notes.Count != level.Notes.Count || kept.Chords.Count != level.Chords.Count ||
                            kept.Anchors.Count != level.Anchors.Count ||
                            kept.HandShapes.Count != level.HandShapes.Count ||
                            kept.FretHandMutes.Count != level.FretHandMutes.Count;
        return lostSomething ? kept : null;
    }

    private static Ladder? Prepare(Arrangement arrangement, RsLadderSpans? spans = null)
    {
        if (arrangement.Levels.Count < 2) return null;
        spans ??= MarkerSpans(PhraseMarkers.All(arrangement));
        var names = spans.Names;
        if (names.Count == 0) return null;

        var levels = arrangement.Levels.OrderBy(l => l.DifficultyIndex).ToList();
        var top = levels[^1].DifficultyIndex;
        var authoredMax = new int[names.Count];
        var anyBelowTop = false;
        for (var i = 0; i < names.Count; i++)
        {
            authoredMax[i] = arrangement.PhraseInfos.TryGetValue(names[i], out var info) &&
                             info.MaxDifficulty < top
                ? Math.Max(0, info.MaxDifficulty)
                : -1;
            anyBelowTop |= authoredMax[i] >= 0;
        }

        return anyBelowTop ? new Ladder(levels, spans, authoredMax) : null;
    }

    /// <summary>The chart's own spans: a span runs from its marker to the next one.</summary>
    private static RsLadderSpans MarkerSpans(List<PhraseMarkers.PhraseMarker> markers) =>
        new([.. markers.Select(m => m.Name)], position =>
        {
            int lo = 0, hi = markers.Count - 1, found = -1;
            while (lo <= hi)
            {
                var mid = (lo + hi) / 2;
                if (markers[mid].Position <= position)
                {
                    found = mid;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }

            return found;
        });

    private static bool IsEmpty<T>(List<T>? items) => items is not { Count: > 0 };

    private static bool Same<T>(List<T>? a, List<T>? b, Func<T, T, bool> equal)
    {
        var countA = a?.Count ?? 0;
        if (countA != (b?.Count ?? 0)) return false;
        for (var i = 0; i < countA; i++)
        {
            if (!equal(a![i], b![i])) return false;
        }

        return true;
    }

    private static void SortByPosition<T>(IList<T> items, Func<T, FractionalPosition> position)
    {
        if (items.Count <= 1) return;
        var sorted = items.OrderBy(position).ToList(); // stable: same-position order survives
        for (var i = 0; i < sorted.Count; i++)
        {
            if (!ReferenceEquals(items[i], sorted[i])) items[i] = sorted[i];
        }
    }

    /// <summary>The levels in difficulty order and the phrase spans over them.
    /// Content before the first span belongs to no phrase and is never touched.</summary>
    private sealed class Ladder(List<ChartLevel> levels, RsLadderSpans spans, int[] authoredMax)
    {
        public List<ChartLevel> Levels { get; } = levels;

        /// <summary>The phrase name of each span, in span order.</summary>
        public IReadOnlyList<string> Names { get; } = spans.Names;

        /// <summary>Per span: the authored max when it is below the top level,
        /// else -1 (fully levelled — nothing to fill, nothing to drop).</summary>
        public int[] AuthoredMax { get; } = authoredMax;

        public int SpanOf(FractionalPosition position) => spans.SpanOf(position);

        /// <summary>The index of the highest level at or below a difficulty, -1 for none.</summary>
        public int LevelAt(int difficulty) => Levels.FindLastIndex(l => l.DifficultyIndex <= difficulty);

        /// <summary>[level][span] → how many notes and chords that level has inside the span.</summary>
        public int[][] SoundCounts()
        {
            var notes = Buckets(static l => l.Notes, static n => n.Position);
            var chords = Buckets(static l => l.Chords, static c => c.Position);
            return [.. notes.Select((level, j) =>
                level.Select((items, span) => (items?.Count ?? 0) + (chords[j][span]?.Count ?? 0)).ToArray())];
        }

        /// <summary>[level][span] → that level's elements inside the span, in
        /// collection order (null when there are none).</summary>
        public List<T>?[][] Buckets<T>(Func<ChartLevel, IList<T>> select, Func<T, FractionalPosition> position)
        {
            if ((long)Levels.Count * Names.Count > MaxBucketCells)
                throw new InvalidDataException("Difficulty levels and phrase spans exceed the bucket budget.");
            var result = new List<T>?[Levels.Count][];
            for (var j = 0; j < Levels.Count; j++)
            {
                var buckets = new List<T>?[Names.Count];
                foreach (var item in select(Levels[j]))
                {
                    var span = SpanOf(position(item));
                    if (span < 0) continue;
                    (buckets[span] ??= []).Add(item);
                }

                result[j] = buckets;
            }

            return result;
        }

        /// <summary>Clones one kind of element from each span's source level into the levels above it
        /// that have none of that kind and, by <paramref name="sounds" />, no note or chord there.</summary>
        public int Fill<T>(int[] sources, int[][] sounds, Func<ChartLevel, IList<T>> select, Func<T, FractionalPosition> position,
            Func<T, T> clone, Func<T, long> entityCount, HashSet<ChartLevel> touched, CloneBudget budget)
        {
            var buckets = Buckets(select, position);
            var copied = 0;
            for (var span = 0; span < Names.Count; span++)
            {
                var source = sources[span];
                if (source < 0 || buckets[source][span] is not { Count: > 0 } content) continue;

                for (var j = source + 1; j < Levels.Count; j++)
                {
                    if (sounds[j][span] > 0 || buckets[j][span] is { Count: > 0 }) continue;
                    var target = select(Levels[j]);
                    foreach (var item in content)
                    {
                        budget.Reserve(entityCount(item));
                        target.Add(clone(item));
                    }
                    copied += content.Count;
                    touched.Add(Levels[j]);
                }
            }

            return copied;
        }

        public IEnumerable<T> Keep<T>(IEnumerable<T> items, Func<T, FractionalPosition> position, bool[] drop)
        {
            foreach (var item in items)
            {
                var span = SpanOf(position(item));
                if (span >= 0 && drop[span]) continue;
                yield return item;
            }
        }
    }
}

/// <summary>The phrase spans a ladder is cut along: one name per span, in order, and
/// the span a position falls in (-1 before the first).</summary>
internal sealed record RsLadderSpans(IReadOnlyList<string> Names, Func<FractionalPosition, int> SpanOf);

/// <summary>What <see cref="RsLevelLadder.ForExport(Arrangement)" /> hands a writer.</summary>
/// <param name="Levels">The levels to write, in the arrangement's own order;
/// a level that lost nothing is the arrangement's own instance.</param>
/// <param name="ShippedMaxDifficulty">The max difficulty each phrase NAME ships
/// with, for every phrase whose authored max is below the top level. A phrase
/// absent from it keeps whatever the writer already resolved.</param>
public sealed record RsLevelLadderExport(
    IReadOnlyList<ChartLevel> Levels,
    IReadOnlyDictionary<string, int> ShippedMaxDifficulty);
