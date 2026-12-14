using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     What a proposal would change, as a dry run shows it: per arrangement, the hand shapes (with the template
///     they hold, its frets and fingers), the FHP anchors and the chord templates that would be added or removed. A
///     changed item is listed as removed in its old form and added in its new one. Read off a scratch copy with the
///     proposal's own action run on it; the live chart is never touched.
/// </summary>
public sealed record ChartChangePreview(IReadOnlyList<ArrangementChangePreview> Arrangements, bool Truncated)
{
    /// <summary>The most items one preview lists, so an answer stays small; past that <see cref="Truncated" /> is set.</summary>
    public const int MaxItems = 300;

    /// <summary>A preview with nothing in it.</summary>
    public static ChartChangePreview None { get; } = new([], false);

    /// <summary>
    ///     Runs <paramref name="action" /> on <paramref name="scratch" /> (a copy, it stays changed) and lists what it
    ///     changed. Steps that write outside the chart write nothing while this runs.
    /// </summary>
    public static ChartChangePreview Of(ChartProject scratch, IChartAction action)
    {
        ArgumentNullException.ThrowIfNull(scratch);
        ArgumentNullException.ThrowIfNull(action);
        using var trial = PlanTrial.Enter();
        var before = new Dictionary<Arrangement, ArrangementItems>(ReferenceEqualityComparer.Instance);
        foreach (var arrangement in scratch.Arrangements) before[arrangement] = Read(arrangement);
        action.Execute();
        var rows = new List<ArrangementChangePreview>();
        var left = MaxItems;
        var truncated = false;
        foreach (var arrangement in scratch.Arrangements.Concat(before.Keys.Where(a => !scratch.Arrangements.Contains(a))))
        {
            var old = before.GetValueOrDefault(arrangement) ?? ArrangementItems.Empty;
            var now = scratch.Arrangements.Contains(arrangement) ? Read(arrangement) : ArrangementItems.Empty;
            var row = new ArrangementChangePreview(scratch.Arrangements.IndexOf(arrangement), arrangement.Name,
                Diff(now.HandShapes, old.HandShapes, ref left, ref truncated), Diff(old.HandShapes, now.HandShapes, ref left, ref truncated),
                Diff(now.Anchors, old.Anchors, ref left, ref truncated), Diff(old.Anchors, now.Anchors, ref left, ref truncated),
                Diff(now.Templates, old.Templates, ref left, ref truncated), Diff(old.Templates, now.Templates, ref left, ref truncated));
            if (row.IsEmpty) continue;
            rows.Add(row);
        }

        return new ChartChangePreview(rows, truncated);
    }

    // The items of one side missing from the other, in order, counted against the cap.
    private static List<T> Diff<T>(List<T> side, List<T> other, ref int left, ref bool truncated)
    {
        var rest = new List<T>(other);
        var found = new List<T>();
        foreach (var item in side)
        {
            if (rest.Remove(item)) continue;
            if (left <= 0)
            {
                truncated = true;
                break;
            }

            found.Add(item);
            left--;
        }

        return found;
    }

    private static ArrangementItems Read(Arrangement arrangement)
    {
        var strings = ChartSoundFacts.StringCount(arrangement);
        var templates = new Dictionary<int, ChordTemplate>();
        foreach (var t in arrangement.ChordTemplates) templates.TryAdd(t.Id, t);
        var shapes = new List<PreviewHandShape>();
        var anchors = new List<PreviewAnchor>();
        for (var l = 0; l < arrangement.Levels.Count; l++)
        {
            var level = arrangement.Levels[l];
            foreach (var h in level.HandShapes.OrderBy(h => h.Position))
            {
                var t = templates.GetValueOrDefault(h.TemplateId);
                shapes.Add(new PreviewHandShape(l, h.Position, h.EndPosition, h.TemplateId, t?.Name ?? "",
                    t is null ? "" : string.Join(",", ChartSoundFacts.FretArray(t, strings)),
                    t is null ? "" : string.Join(",", ChartSoundFacts.FingerArray(t, strings))));
            }

            foreach (var a in level.Anchors.OrderBy(a => a.Position)) anchors.Add(new PreviewAnchor(l, a.Position, a.Fret, a.Width));
        }

        var list = arrangement.ChordTemplates.Select(t => new PreviewTemplate(t.Id, t.Name ?? "",
            string.Join(",", ChartSoundFacts.FretArray(t, strings)), string.Join(",", ChartSoundFacts.FingerArray(t, strings)), t.IsArpeggio)).ToList();
        return new ArrangementItems(shapes, anchors, list);
    }

    private sealed record ArrangementItems(List<PreviewHandShape> HandShapes, List<PreviewAnchor> Anchors, List<PreviewTemplate> Templates)
    {
        public static ArrangementItems Empty => new([], [], []);
    }
}

/// <summary>What a proposal adds to and removes from one arrangement; its index is −1 when the proposal deletes it.</summary>
public sealed record ArrangementChangePreview(
    int Index,
    string Name,
    IReadOnlyList<PreviewHandShape> AddedHandShapes,
    IReadOnlyList<PreviewHandShape> RemovedHandShapes,
    IReadOnlyList<PreviewAnchor> AddedAnchors,
    IReadOnlyList<PreviewAnchor> RemovedAnchors,
    IReadOnlyList<PreviewTemplate> AddedTemplates,
    IReadOnlyList<PreviewTemplate> RemovedTemplates)
{
    /// <summary>True when nothing in this arrangement would change.</summary>
    public bool IsEmpty => AddedHandShapes.Count + RemovedHandShapes.Count + AddedAnchors.Count + RemovedAnchors.Count +
        AddedTemplates.Count + RemovedTemplates.Count == 0;
}

/// <summary>A hand shape: level, span, the template it holds and that template's frets and fingers (comma lists, −1 for none).</summary>
public sealed record PreviewHandShape(int Level, FractionalPosition Start, FractionalPosition End, int TemplateId, string TemplateName,
    string Frets, string Fingers);

/// <summary>An FHP anchor on a level.</summary>
public sealed record PreviewAnchor(int Level, FractionalPosition At, int Fret, int Width);

/// <summary>A chord template: id, name, frets and fingers (comma lists, −1 for none) and the arpeggio flag.</summary>
public sealed record PreviewTemplate(int Id, string Name, string Frets, string Fingers, bool Arpeggio);
