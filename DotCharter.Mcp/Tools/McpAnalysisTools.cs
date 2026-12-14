using DotCharter.Core.Diff;
using DotCharter.Core.Linking;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The analyses that compare measure content (<see cref="MeasureContentIndex" />), diff two
///     arrangements (<see cref="ChartDiffEngine" />) or build the quality report. The project is
///     copied on the UI thread and the work runs on the copy off it, as <c>get_findings</c> does.
///     Content is always the hardest level, the one linked measures compare.
/// </summary>
internal sealed class McpAnalysisTools(ChartQualityReporter reporter, IUiDispatcher ui, IMcpOpenChart chart)
{
    /// <summary>FHP only: what is played plus the fret-hand position, no hand shapes or fingers.</summary>
    private static readonly MeasureContentOptions HandPosition = MeasureContentOptions.Detection with
    {
        IncludeHandShapes = false,
        IncludeFingering = false
    };

    /// <summary>
    ///     Measures that two arrangements of one link class play the same (sounds and techniques) but
    ///     with a different fret-hand position: the first place each pair differs.
    /// </summary>
    public async Task<object> FhpAsync(CompareArgs args)
    {
        var set = await ui.InvokeAsync(() =>
        {
            var live = McpArrangementSet.Open(chart, args.Arrangements, 2);
            return live.On(ChartProjectCloner.Clone(live.Project, retainIdentities: true));
        });
        var beats = set.Project.Beats;
        var measures = MeasureGrid.Build(beats);
        var rows = new List<(int Measure, object Row)>();
        var samePairs = 0;
        foreach (var part in set.Picked.Where(p => LinkCompatibility.Signature(p.Arrangement) != null)
                     .GroupBy(p => LinkCompatibility.Signature(p.Arrangement)!, StringComparer.Ordinal).Select(g => g.ToList()))
        {
            var sounds = part.Select(p => MeasureContentIndex.ForHardestLevel(p.Arrangement, beats, MeasureContentOptions.SoundsOnly)).ToList();
            var hands = part.Select(p => MeasureContentIndex.ForHardestLevel(p.Arrangement, beats, HandPosition)).ToList();
            for (var m = 0; m < measures.Count; m++)
            {
                var played = sounds.Select(s => s.KeyFor(m)).ToList();
                for (var i = 0; i < part.Count; i++)
                {
                    for (var j = i + 1; j < part.Count; j++)
                    {
                        if (played[i].IsEmpty || !played[i].Equals(played[j])) continue;
                        samePairs++;
                        if (MeasureContentDifference.Between(hands[i].KeyFor(m), hands[j].KeyFor(m)) is not { } difference) continue;
                        rows.Add((m, FhpRow(set, measures[m], part[i].Index, part[j].Index, difference)));
                    }
                }
            }
        }

        var ordered = rows.OrderBy(r => r.Measure).Select(r => r.Row).ToList();
        return set.Page("differences", ordered, args.Cursor, McpCompareTools.MaxRows, new() { ["samePairs"] = samePairs });
    }

    /// <summary>
    ///     What changes from one arrangement to another on their hardest levels: sounds, anchors, hand
    ///     shapes, fret-hand mutes, sections, phrases and tone changes, plus the header fields.
    /// </summary>
    public async Task<object> DiffAsync(DiffArgs args)
    {
        var (set, from, to) = await ui.InvokeAsync(() =>
        {
            var live = McpArrangementSet.Open(chart, [args.From, args.To], 2);
            return (live, ChartProjectCloner.CloneArrangement(live.Picked[0].Arrangement, retainIdentities: true), ChartProjectCloner.CloneArrangement(live.Picked[1].Arrangement, retainIdentities: true));
        });
        var (fromStrings, toStrings) = (ChartSoundFacts.StringCount(from), ChartSoundFacts.StringCount(to));
        KeepHardest(from);
        KeepHardest(to);
        var result = ChartDiffEngine.Diff(from, to);

        var rows = result.Levels.SelectMany(l => l.Entries)
            .Select(d => (d.Position, d.Change, Row: SoundRow(set, d, from, to, fromStrings, toStrings)))
            .Concat(result.Structure.Where(s => Timed(s.Kind))
                .Select(s => (s.Position, s.Change, Row: StructureRow(set, s))))
            .OrderBy(r => r.Position)
            .ToList();
        var header = result.Structure.FirstOrDefault(s => s.Kind == ChartDiffElementKind.ArrangementHeader)?.ChangedFields;
        var byMeasure = rows.GroupBy(r => set.Grid.MeasureOf(r.Position))
            .Select(g => new { measure = g.Key, count = g.Count() }).ToList();
        return set.Page("differences", [.. rows.Select(r => r.Row)], args.Cursor, McpCompareTools.MaxRows, new()
        {
            ["added"] = rows.Count(r => r.Change == ChartDiffChange.Added),
            ["removed"] = rows.Count(r => r.Change == ChartDiffChange.Removed),
            ["changed"] = rows.Count(r => r.Change == ChartDiffChange.Changed),
            ["headerFields"] = header is { Count: > 0 } ? header : null,
            ["byMeasure"] = byMeasure
        });
    }

    /// <summary>
    ///     One row per arrangement: difficulty, counts, how many measures repeat inside it, how many it
    ///     shares with each compatible arrangement at the same place, its linked share and its findings.
    /// </summary>
    public async Task<object> OverviewAsync(OverviewArgs args)
    {
        var (set, linked, audioLengthMs) = await ui.InvokeAsync(() =>
        {
            var live = McpArrangementSet.Open(chart, args.Arrangements, 1);
            var measures = MeasureGrid.Build(live.Project.Beats);
            var linkedMeasures = live.Picked.Select(p => LinkedMeasures(live.Project, p.Arrangement, measures)).ToList();
            return (live.On(ChartProjectCloner.Clone(live.Project, retainIdentities: true)), linkedMeasures, chart.AudioLengthMs);
        });
        var beats = set.Project.Beats;
        var grid = MeasureGrid.Build(beats);
        var findings = reporter.Build(set.Project, audioLengthMs).Findings;
        var keys = set.Picked.Select(p =>
        {
            var index = MeasureContentIndex.ForHardestLevel(p.Arrangement, beats);
            return Enumerable.Range(0, grid.Count).Select(m => index.KeyFor(m)).ToArray();
        }).ToList();

        var rows = set.Picked.Select((p, i) =>
        {
            var a = p.Arrangement;
            var hardest = a.Levels.MaxBy(l => l.DifficultyIndex);
            var played = keys[i].Count(k => !k.IsEmpty);
            var mine = findings.Where(f => ReferenceEquals(f.Arrangement, a)).ToList();
            return new
            {
                index = p.Index,
                name = a.Name,
                type = a.ArrangementType.ToString(),
                difficulty = Math.Round(ChartDifficultyEstimator.Estimate(a, beats), 2),
                levels = a.Levels.Count,
                notes = hardest?.Notes.Count ?? 0,
                chords = hardest?.Chords.Count ?? 0,
                playedMeasures = played,
                repeatedMeasures = keys[i].Where(k => !k.IsEmpty).GroupBy(k => k).Where(g => g.Count() > 1).Sum(g => g.Count()),
                linkedMeasures = linked[i],
                linkedShare = played == 0 ? 0 : Math.Round(Math.Min(1.0, (double)linked[i] / played), 3),
                sameAs = set.Picked.Select((q, j) => (q, j)).Where(o => o.j != i && LinkCompatibility.CanShare(a, o.q.Arrangement))
                    .Select(o => new { arrangement = o.q.Index, measures = SameMeasures(keys[i], keys[o.j]) }).ToList(),
                findings = new
                {
                    errors = mine.Count(f => f.Severity == QualitySeverity.Error),
                    important = mine.Count(f => f.Severity == QualitySeverity.Important),
                    warnings = mine.Count(f => f.Severity == QualitySeverity.Warning)
                }
            };
        }).ToList();
        return new
        {
            projectId = set.Project.ProjectId,
            projectRevision = set.Revision,
            measures = set.Grid.MeasureCount,
            arrangements = rows
        };
    }

    private static object FhpRow(McpArrangementSet set, MeasureSpan span, int first, int second, MeasureContentDifference difference) => new
    {
        measure = set.Grid.MeasureOf(span.Start),
        arrangements = new[] { first, second },
        kind = McpArrangementSet.Camel(difference.Kind),
        at = difference.Beat is { } beat ? set.Pos(span.Start + beat) : null,
        values = new[] { difference.Reference, difference.Other }
    };

    private static int SameMeasures(MeasureContentKey[] mine, MeasureContentKey[] other) =>
        mine.Where((k, m) => !k.IsEmpty && k.Equals(other[m])).Count();

    private static int LinkedMeasures(ChartProject project, Arrangement arrangement, IReadOnlyList<MeasureSpan> measures)
    {
        var placements = project.LinkGroups.SelectMany(g => g.Placements).Where(p => ReferenceEquals(p.Arrangement, arrangement)).ToList();
        return measures.Count(m => placements.Any(p => m.Start >= p.Position && m.Start < p.EndPosition));
    }

    /// <summary>Leaves the copy only its hardest level, as level 0, so the diff pairs the two hardest levels.</summary>
    internal static void KeepHardest(Arrangement copy)
    {
        var hardest = copy.Levels.MaxBy(l => l.DifficultyIndex);
        copy.Levels.Clear();
        if (hardest is null) return;
        hardest.DifficultyIndex = 0;
        copy.Levels.Add(hardest);
    }

    private static bool Timed(ChartDiffElementKind kind) => kind is ChartDiffElementKind.Anchor or ChartDiffElementKind.HandShape
        or ChartDiffElementKind.FretHandMute or ChartDiffElementKind.EventPoint or ChartDiffElementKind.ToneChange;

    internal static Dictionary<string, object?> SoundRow(McpArrangementSet set, ChartSoundDiff d, Arrangement from, Arrangement to,
        int fromStrings, int toStrings)
    {
        var row = new Dictionary<string, object?>
        {
            ["change"] = McpArrangementSet.Camel(d.Change),
            ["kind"] = McpArrangementSet.Camel(d.Kind),
            ["at"] = set.Pos(d.Position)
        };
        if (d.StringIndex >= 0) row["string"] = d.StringIndex;
        if (d.OldNote is { } oldNote) row["fromFret"] = oldNote.Fret;
        if (d.NewNote is { } newNote) row["toFret"] = newNote.Fret;
        if (d.OldChord is { } oldChord) row["fromFrets"] = Frets(from, oldChord, fromStrings);
        if (d.NewChord is { } newChord) row["toFrets"] = Frets(to, newChord, toStrings);
        if (d.ChangedFields.Count > 0) row["fields"] = d.ChangedFields;
        return row;
    }

    private static Dictionary<string, object?> StructureRow(McpArrangementSet set, ChartStructureDiff s)
    {
        var row = new Dictionary<string, object?>
        {
            ["change"] = McpArrangementSet.Camel(s.Change),
            ["kind"] = s.Kind == ChartDiffElementKind.EventPoint ? "marker" : McpArrangementSet.Camel(s.Kind),
            ["at"] = set.Pos(s.Position),
            ["label"] = s.Label
        };
        if (s.ChangedFields.Count > 0) row["fields"] = s.ChangedFields;
        return row;
    }

    private static int[]? Frets(Arrangement arrangement, Chord chord, int strings) =>
        arrangement.ChordTemplates.FirstOrDefault(t => t.Id == chord.TemplateId) is { } template
            ? ChartSoundFacts.FretArray(template, strings)
            : null;
}
