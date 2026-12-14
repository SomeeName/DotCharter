using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Sync;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The comparisons that read arrangement-level data only (markers, tone changes, chord
///     templates), so they run on the UI thread like the other read tools. Each lists only where the
///     arrangements disagree, one value per picked arrangement in the order of <c>arrangements</c>,
///     and counts the places where they agree.
/// </summary>
internal static partial class McpCompareTools
{
    /// <summary>The most comparison rows one page holds.</summary>
    public const int MaxRows = 500;

    public static object Structure(IMcpOpenChart chart, CompareArgs args)
    {
        var set = McpArrangementSet.Open(chart, args.Arrangements, 2);
        var (rows, agreeing) = StructureRows(set);
        var counts = set.Picked.Select(p => new
        {
            arrangement = p.Index,
            sections = p.Arrangement.EventPoints.Count(e => e.Section.Length > 0),
            phrases = p.Arrangement.EventPoints.Count(e => e.Phrase.Length > 0)
        }).ToList();
        var ordered = rows.OrderBy(r => r.Position).ThenBy(r => r.Kind).Select(r => r.Row).ToList();
        return set.Page("differences", ordered, args.Cursor, MaxRows, new() { ["counts"] = counts, ["agreeing"] = agreeing });
    }

    public static object Tones(IMcpOpenChart chart, CompareArgs args)
    {
        var set = McpArrangementSet.Open(chart, args.Arrangements, 2);
        var (changes, agreeing) = ToneRows(set);
        var rows = changes.Select(r => (object)new { at = set.Pos(r.Position), tones = r.Tones }).ToList();
        var slots = set.Picked.Select(p => new
        {
            arrangement = p.Index,
            @base = p.Arrangement.ToneBase,
            a = p.Arrangement.ToneA,
            b = p.Arrangement.ToneB,
            c = p.Arrangement.ToneC,
            d = p.Arrangement.ToneD,
            changes = p.Arrangement.ToneChanges.Count
        }).ToList();
        return set.Page("differences", rows, args.Cursor, MaxRows, new() { ["slots"] = slots, ["agreeing"] = agreeing });
    }

    /// <summary>The section and phrase places where the picked arrangements disagree (kind 0 section, 1 phrase), and how many agree.</summary>
    private static (List<(FractionalPosition Position, int Kind, object Row)> Rows, int Agreeing) StructureRows(McpArrangementSet set)
    {
        var rows = new List<(FractionalPosition Position, int Kind, object Row)>();
        var agreeing = 0;
        var kinds = new (string Name, Func<EventPoint, string> Pick)[] { ("section", e => e.Section), ("phrase", e => e.Phrase) };
        for (var k = 0; k < kinds.Length; k++)
        {
            var (kind, pick) = kinds[k];
            var byArrangement = set.Picked.Select(p => Markers(p.Arrangement.EventPoints, pick)).ToList();
            foreach (var position in byArrangement.SelectMany(d => d.Keys).Distinct().Order())
            {
                var names = byArrangement.Select(d => d.GetValueOrDefault(position)).ToList();
                if (AllEqual(names)) agreeing++;
                else rows.Add((position, k, new { kind, at = set.Pos(position), names }));
            }
        }

        return (rows, agreeing);
    }

    /// <summary>The tone-change places where the picked arrangements disagree, one tone key (or null) each, and how many agree.</summary>
    private static (List<(FractionalPosition Position, List<string?> Tones)> Rows, int Agreeing) ToneRows(McpArrangementSet set)
    {
        var byArrangement = set.Picked.Select(p => p.Arrangement.ToneChanges.GroupBy(c => c.Position)
            .ToDictionary(g => g.Key, g => (string?)g.First().ToneName)).ToList();
        var rows = new List<(FractionalPosition, List<string?>)>();
        var agreeing = 0;
        foreach (var position in byArrangement.SelectMany(d => d.Keys).Distinct().Order())
        {
            var tones = byArrangement.Select(d => d.GetValueOrDefault(position)).ToList();
            if (AllEqual(tones)) agreeing++;
            else rows.Add((position, tones));
        }

        return (rows, agreeing);
    }

    /// <summary>
    ///     Chord shapes (frets) used under more than one name. Shapes are compared only between
    ///     arrangements with the same strings, tuning and capo, where the same frets sound the same.
    /// </summary>
    public static object ChordNames(IMcpOpenChart chart, CompareArgs args)
    {
        var set = McpArrangementSet.Open(chart, args.Arrangements, 1);
        var rows = new List<object>();
        var shapes = 0;
        foreach (var tuning in set.Picked.GroupBy(p => PitchClass(p.Arrangement), StringComparer.Ordinal))
        {
            var uses = tuning.SelectMany(TemplateUses).ToList();
            foreach (var shape in uses.GroupBy(u => ChartSoundFacts.Signature(u.Template), StringComparer.Ordinal))
            {
                shapes++;
                var names = shape.GroupBy(u => u.Template.Name ?? "", StringComparer.Ordinal).ToList();
                if (names.Count < 2) continue;
                var first = shape.First();
                rows.Add(new
                {
                    frets = ChartSoundFacts.FretArray(first.Template, ChartSoundFacts.StringCount(first.Arrangement)),
                    names = names.Select(n => new
                    {
                        name = n.Key,
                        uses = n.Select(u => new { arrangement = u.Index, templateId = u.Template.Id, count = u.Count }).ToList()
                    }).ToList()
                });
            }
        }

        return set.Page("differences", rows, args.Cursor, MaxRows, new() { ["shapes"] = shapes });
    }

    private static Dictionary<FractionalPosition, string> Markers(IEnumerable<EventPoint> points, Func<EventPoint, string> pick)
    {
        var markers = new Dictionary<FractionalPosition, string>();
        foreach (var point in points)
        {
            var name = pick(point);
            if (name.Length > 0) markers.TryAdd(point.Position, name);
        }

        return markers;
    }

    private static bool AllEqual(List<string?> values) => values.All(v => string.Equals(v, values[0], StringComparison.Ordinal));

    private static string PitchClass(Arrangement arrangement) =>
        $"{ChartSoundFacts.StringCount(arrangement)}|{string.Join(",", arrangement.Tuning)}|{arrangement.Capo}";

    /// <summary>
    ///     What a copyEdits step from <c>from</c> onto <c>to</c> would carry over, read without changing anything
    ///     (<see cref="ArrangementSoundSync.Preview" />): or, for a pair the step refuses, the code and the reason.
    /// </summary>
    public static object Sync(IMcpOpenChart chart, SyncArgs args)
    {
        var set = McpArrangementSet.Open(chart, [args.From, args.To], 2);
        var (from, to) = (set.Picked[0], set.Picked[1]);
        var pair = new { from = new { index = from.Index, name = from.Arrangement.Name }, to = new { index = to.Index, name = to.Arrangement.Name } };
        if (CopyEditsCompatibility.Check(from.Arrangement, to.Arrangement) is { } refused)
            return new { projectRevision = set.Revision, pair, compatible = false, code = refused.Code, reason = refused.Reason };

        var step = new CopyEditsStep(new ChartArrangementTarget(from.Index, from.Arrangement.Name),
            new ChartArrangementTarget(to.Index, to.Arrangement.Name), CopyEditsFeatures.Of(args.Features), args.FromMeasure,
            args.ToMeasure);
        if (step.Features == ArrangementSyncFeatures.None) throw new McpToolException("features names no kind of edit; give at least one or leave it out");
        var options = CopyEditsCompatibility.OptionsOf(set.Project, step) ?? throw new McpToolException(
            $"measures {args.FromMeasure} to {args.ToMeasure} are not in 1 to {set.Project.Beats.Count(b => b.IsMeasure)}");
        var s = ArrangementSoundSync.Preview(from.Arrangement, to.Arrangement, options);
        return new
        {
            projectRevision = set.Revision,
            pair,
            selection = new
            {
                techniques = options.Copies(ArrangementSyncFeatures.Techniques),
                fingerings = options.Copies(ArrangementSyncFeatures.Fingerings),
                handShapes = options.Copies(ArrangementSyncFeatures.HandShapes),
                anchors = options.Copies(ArrangementSyncFeatures.Anchors),
                fromMeasure = args.FromMeasure ?? 1,
                toMeasure = args.ToMeasure ?? set.Project.Beats.Count(b => b.IsMeasure)
            },
            compatible = true,
            wouldChange = s.WouldChangeAnything,
            byPitch = s.ByPitch,
            sharedSounds = s.SharedSounds,
            soundsChanged = s.SoundsChanged,
            unmatchedSounds = s.UnmatchedSounds,
            openStringsSkipped = s.OpenStringsSkipped,
            handShapes = s.HandShapes,
            handShapesLeft = s.HandShapesLeft,
            anchors = s.Anchors,
            anchorsLeft = s.AnchorsLeft,
            templates = s.Templates,
            rule = new
            {
                mappings = s.RuleMappings,
                fingerings = s.RuleFingerings,
                handShapes = s.RuleHandShapes,
                anchors = s.RuleAnchors,
                conflicts = s.RuleConflicts
            }
        };
    }

    /// <summary>The arrangement's templates that chords or hand shapes use, with the use count.</summary>
    private static IEnumerable<(int Index, Arrangement Arrangement, ChordTemplate Template, int Count)> TemplateUses(McpPick pick)
    {
        var counts = pick.Arrangement.Levels.SelectMany(l => l.Chords.Select(c => c.TemplateId).Concat(l.HandShapes.Select(h => h.TemplateId)))
            .GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());
        return pick.Arrangement.ChordTemplates
            .Where(t => t.Frets.Count > 0 && counts.ContainsKey(t.Id))
            .GroupBy(t => t.Id).Select(g => g.First())
            .Select(t => (pick.Index, pick.Arrangement, t, counts[t.Id]));
    }
}
