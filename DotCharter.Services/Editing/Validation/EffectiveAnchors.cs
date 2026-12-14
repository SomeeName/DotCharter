namespace DotCharter.Services.Editing.Validation;

/// <summary>
///     The anchors of a level as the EXPORT writes them, which is what DLC Builder checks: the chart's own
///     anchors plus the implicit ones the export puts on every phrase start (DdImprover.FixPhraseStartAnchors).
///     At a phrase start with no anchor of its own, the export copies the anchor in force there. When none
///     is in force yet, it copies the next anchor if that sits on a phrase start too, otherwise it moves
///     that anchor back to the phrase start. Mover phrases are left out, as in <see cref="Rules.AnchorRule" />.
///     <para>
///         Every rule that asks which anchor is active, previous or exactly at a time goes through this list
///         (via <see cref="ArrangementValidationContext.ActiveAnchor" /> and its siblings), so the chart is
///         judged the way DLC Builder judges the exported file.
///     </para>
/// </summary>
internal sealed class EffectiveAnchors
{
    private EffectiveAnchors(List<FretAnchor> all, List<(FretAnchor Implied, FretAnchor Source)> implied)
    {
        All = all;
        Implied = implied;
    }

    /// <summary>The chart's anchors with the implied ones added (and a moved one replaced).</summary>
    public IReadOnlyList<FretAnchor> All { get; }

    /// <summary>Each implied phrase-start anchor with the chart anchor it comes from.</summary>
    public IReadOnlyList<(FretAnchor Implied, FretAnchor Source)> Implied { get; }

    public static EffectiveAnchors Build(ChartLevel level, ArrangementValidationContext context)
    {
        var all = level.Anchors.ToList();
        var implied = new List<(FretAnchor, FretAnchor)>();
        if (all.Count == 0) return new EffectiveAnchors(all, implied);

        var chartAnchors = all.ToArray();
        foreach (var phrase in context.PlayablePhrases)
        {
            if (chartAnchors.Any(a => a.Position == phrase.Position)) continue;
            if (context.IsOnMoverPhraseBoundary(phrase.Position.GetPositionMs(context.Beats))) continue;

            FretAnchor? active = null;
            foreach (var a in chartAnchors)
            {
                if (a.Position <= phrase.Position) active = a;
            }

            if (active != null)
            {
                var copy = new FretAnchor(phrase.Position, active.Fret, active.Width);
                all.Add(copy);
                implied.Add((copy, active));
                continue;
            }

            var next = chartAnchors.Where(a => a.Position > phrase.Position).MinBy(a => a.Position);
            if (next == null) continue;

            var atNextPhrase = context.PlayablePhrases.Any(p => p.Position == next.Position);
            var placed = new FretAnchor(phrase.Position, next.Fret, next.Width);
            if (!atNextPhrase) all.Remove(next);
            all.Add(placed);
            implied.Add((placed, next));
        }

        return new EffectiveAnchors(all, implied);
    }
}
