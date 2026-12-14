using DotCharter.Services.Editing.Fingering;

namespace DotCharter.Services.Editing.Arrangements;

/// <summary>
///     The chord shapes of a tuning conversion: each shape (a template's frets, or a chord's own notes when it has no
///     template) is placed once per octave shift and reused by every chord and hand shape that plays it. A shape that
///     moves gets a NEW template (shared templates are never changed in place); one that stays keeps its id.
/// </summary>
internal sealed class TuningTemplateMap(
    Arrangement copy,
    TuningNeck from,
    TuningNeck to,
    IFingeringGenerationService fingering,
    ArrangementFingeringStyle? songStyle)
{
    private readonly Dictionary<string, Placed> _cache = [];
    private readonly List<ChordTemplate> _created = [];
    private readonly HashSet<int> _originalIds = [.. copy.ChordTemplates.Select(t => t.Id)];

    /// <summary>Where each string of <paramref name="shape" /> goes (null: left out), and the template id to use.</summary>
    public Placed Resolve(int templateId, IReadOnlyDictionary<int, int> shape, int shift, int handFret)
    {
        var key = $"{templateId}|{shift}|{string.Join(",", shape.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}:{kv.Value}"))}";
        if (_cache.TryGetValue(key, out var cached)) return cached;

        var strings = shape.Keys.Order().ToList();
        var parts = new List<PlacementPart>();
        var placedStrings = new List<int>();
        foreach (var s in strings)
        {
            if (from.MidiFor(s, shape[s]) is not { } pitch) continue;
            parts.Add(new PlacementPart(pitch + shift, from.OpenPitch(s) ?? 0, shift == 0 ? to.KeepString(from, s) : -1));
            placedStrings.Add(s);
        }

        var placement = TuningPlacement.Place(to, parts, handFret);
        var map = strings.ToDictionary(s => s, _ => ((int String, int Fret)?)null);
        for (var i = 0; i < placedStrings.Count; i++) map[placedStrings[i]] = placement[i];

        var identity = map.All(kv => kv.Value is var (s, f) && s == kv.Key && f == shape[kv.Key]);
        // Kept: every string only renamed (same open note, same fret); the refret engine has nothing to redo.
        var kept = shift == 0 && map.All(kv => kv.Value is var (s, f) && s == to.KeepString(from, kv.Key) && f == shape[kv.Key]);
        var id = templateId;
        if (!identity && copy.FindChordTemplate(templateId) is { } template) id = Create(template, map).Id;
        var result = new Placed(map, id, !kept);
        _cache[key] = result;
        return result;
    }

    /// <summary>Removes the source's templates nothing plays any more whose frets the new tuning does not keep.</summary>
    public void DropStaleTemplates()
    {
        var used = copy.Levels.SelectMany(l => l.Chords.Select(c => c.TemplateId).Concat(l.HandShapes.Select(h => h.TemplateId)))
            .ToHashSet();
        var stale = copy.ChordTemplates
            .Where(t => _originalIds.Contains(t.Id) && !used.Contains(t.Id) && !t.Frets.Keys.All(s => to.SameString(from, s)))
            .ToList();
        foreach (var template in stale) copy.ChordTemplates.Remove(template);
    }

    private ChordTemplate Create(ChordTemplate source, Dictionary<int, (int String, int Fret)?> map)
    {
        var frets = new Dictionary<int, int>();
        var ghosts = 0;
        foreach (var (oldString, target) in map)
        {
            if (target is not var (s, f)) continue;
            frets[s] = f;
            if (source.IsGhost(oldString)) ghosts |= ChordTemplate.GhostBit(s);
        }

        var flavour = ArpeggioFlavour.Of(source);
        var existing = _created.FirstOrDefault(t =>
            t.Name == source.Name && t.NopInRs == source.NopInRs && t.GhostMask == ghosts && flavour.Matches(t) && t.HasFrets(frets));
        if (existing != null) return existing;

        var created = source.Clone();
        created.Id = copy.ChordTemplates.Count == 0 ? 0 : copy.ChordTemplates.Max(t => t.Id) + 1;
        created.Frets = frets;
        created.GhostMask = ghosts;
        // A pinned grip's fingers are the charter's: they move with their strings instead of being suggested again.
        created.Fingers = source.IsPinned ? MovedFingers(source, map) : Fingers(created);
        copy.ChordTemplates.Add(created);
        _created.Add(created);
        return created;
    }

    private static Dictionary<int, int> MovedFingers(ChordTemplate source, Dictionary<int, (int String, int Fret)?> map) =>
        source.Fingers.Where(kv => map.TryGetValue(kv.Key, out var target) && target != null)
            .ToDictionary(kv => map[kv.Key]!.Value.String, kv => kv.Value);

    private Dictionary<int, int> Fingers(ChordTemplate template)
    {
        template.Fingers = [];
        if (fingering.SuggestFingeringFor(copy, template, songStyle) is { Fingers.Count: > 0 } suggested)
            return new Dictionary<int, int>(suggested.Fingers);

        // The refret engine's fallback: the lowest fret takes finger 1, higher frets step up to the pinky.
        var fretted = template.Frets.Where(kv => kv.Value > 0).ToList();
        if (fretted.Count == 0) return [];
        var minFret = fretted.Min(kv => kv.Value);
        return fretted.ToDictionary(kv => kv.Key, kv => Math.Clamp(kv.Value - minFret + 1, 1, 4));
    }

    /// <summary>
    ///     A shape's strings mapped to their new (string, fret), null when left out, its template id, and whether it moved
    ///     beyond renaming its strings.
    /// </summary>
    internal sealed record Placed(IReadOnlyDictionary<int, (int String, int Fret)?> Map, int TemplateId, bool Moved);
}
