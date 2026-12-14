using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.HandShapes;

/// <summary>
///     The grips one let-ring pass binds its hand shapes to. A grip minted from the suggestion is fingered the way
///     the FHP at the shape's start plays it (<see cref="ChordFingeringFollower.FollowAnchor" />), so a new shape
///     never states a finger 1 the anchor contradicts (E04).
/// </summary>
internal sealed class HeldGripBatch(IChordNamingPolicy policy, Arrangement arrangement, ArrangementFingeringStyle? songStyle,
    IReadOnlyList<FretAnchor>? anchors = null)
{
    private readonly List<ChordTemplate> _minted = [];
    private readonly List<ChordTemplate> _resolved = [];

    public Dictionary<int, int> Held { get; } = [];

    public bool Bind(HandShape shape, Dictionary<int, int> played, int openingStrings)
    {
        if (Held.Count == 0 && played.Count == 0) return false;

        var frets = new Dictionary<int, int>(Held);
        foreach (var (guitarString, fret) in played) frets[guitarString] = fret;
        var grip = ResolveGrip(frets, anchors == null ? null : FretAnchorLookup.InEffectAt(anchors, shape.Position));
        var mask = 0;
        foreach (var guitarString in frets.Keys) mask |= ChordTemplate.GhostBit(guitarString);
        mask &= ~openingStrings;

        // An explicit zero tells the inspector to show the bar's grip even over a partial strum.
        if (shape.TemplateId == grip.Id && shape.GhostMask == mask) return false;

        shape.TemplateId = grip.Id;
        shape.GhostMask = mask;
        return true;
    }

    public bool Commit(IHistoryService history, IChartAction shapes, string labelKey) => history.Do(Build(shapes, labelKey));

    /// <summary>The grips this batch minted and <paramref name="shapes" /> as ONE action that has not run.</summary>
    public CompositeAction Build(IChartAction shapes, string labelKey) =>
        new([new AddChordTemplatesAction(arrangement.ChordTemplates, _minted), shapes]) { LabelKey = labelKey };

    private ChordTemplate ResolveGrip(Dictionary<int, int> frets, FretAnchor? anchor)
    {
        var match = _resolved.FirstOrDefault(t => MapEquality.SameEntries(t.Frets, frets));
        if (match != null) return match;

        match = arrangement.ChordTemplates.FirstOrDefault(t => t.Id >= 0 &&
            MapEquality.SameEntries(t.Frets, frets) &&
            (t.Fingers.Count > 0 || frets.Values.All(f => f <= arrangement.Capo)));
        if (match != null)
        {
            _resolved.Add(match);
            return match;
        }

        // Not cached by frets: a mint's fingers follow the shape's anchor, and ResolveAuthored matches on them.
        var seed = ChordTemplateResolver.SuggestGrip(policy, arrangement, frets, songStyle: songStyle);
        ChordFingeringFollower.FollowAnchor(seed, anchor, arrangement.Capo);
        return ChordTemplateResolver.ResolveAuthored(arrangement, seed, _minted);
    }
}
