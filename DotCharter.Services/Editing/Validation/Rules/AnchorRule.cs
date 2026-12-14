using DotCharter.Core.Linking;

namespace DotCharter.Services.Editing.Validation.Rules;

/// <summary>
///     Anchor-placement checks: anchor inside hand shape (with separate issue
///     type when also on a phrase boundary) and anchor too close to the end of
///     an unpitched slide. Mover-phrase anchors are skipped — they are allowed
///     by the in-game engine.
/// </summary>
public sealed class AnchorRule : IArrangementRule
{
    private readonly IConfigurationService? _config;

    public AnchorRule()
    {
    }

    public AnchorRule(IConfigurationService config) => _config = config;

    public void Validate(ArrangementValidationContext context, ICollection<ArrangementIssue> issues)
    {
        var beats = context.Beats;
        var spacing = _config == null ? SpacingGap.AppDefault : ChartSpacingEnforcer.SpacingGapOf(_config.LoadAppConfig());

        foreach (var level in context.Arrangement.Levels)
        {
            if (level.Anchors.Count == 0) continue;

            // DLC Builder checks the EXPORTED level in whole milliseconds: a note's end is its rounded
            // time plus its rounded sustain, a sustain-less unpitched slide ends at its own time, and
            // the export gives every phrase an anchor at its start.
            var slideEndsMs = new List<int>();
            foreach (var n in level.Notes)
            {
                if (!n.UnpitchedSlide) continue;
                var startMs = (int)Math.Round(n.Position.GetPositionMs(beats));
                slideEndsMs.Add(startMs + (int)Math.Round(n.EndPosition.GetPositionMs(beats)) - startMs);
            }

            foreach (var anchor in level.Anchors)
            {
                var aMs = anchor.Position.GetPositionMs(beats);
                if (context.IsOnMoverPhraseBoundary(aMs)) continue;

                HandShape? containing = null;
                foreach (var hs in level.HandShapes)
                {
                    if (anchor.Position > hs.Position && anchor.Position < hs.EndPosition)
                    {
                        containing = hs;
                        break;
                    }
                }

                if (containing != null)
                {
                    var type = context.IsOnPhraseBoundary(aMs)
                        ? ArrangementIssueType.AnchorInsideHandShapeAtPhraseBoundary
                        : ArrangementIssueType.AnchorInsideHandShape;
                    var key = type == ArrangementIssueType.AnchorInsideHandShapeAtPhraseBoundary
                        ? "Validation_AnchorInsideHandShapeAtPhraseBoundary"
                        : "Validation_AnchorInsideHandShape";
                    issues.Add(ArrangementIssues.Make(type, key, aMs, anchor: anchor, handShape: containing, spacing: spacing));
                }

                var roundedMs = (int)Math.Round(aMs);
                foreach (var endMs in slideEndsMs)
                {
                    if (Math.Abs(roundedMs - endMs) < 4)
                    {
                        issues.Add(ArrangementIssues.Make(ArrangementIssueType.AnchorCloseToUnpitchedSlide,
                            "Validation_AnchorCloseToUnpitchedSlide", aMs, anchor: anchor));
                        break;
                    }
                }
            }

            // The export gives every phrase an anchor at its start (see EffectiveAnchors).
            foreach (var (implied, source) in context.EffectiveAnchorsFor(level).Implied)
            {
                var phraseMs = implied.Position.GetPositionMs(beats);
                var roundedMs = (int)Math.Round(phraseMs);
                foreach (var endMs in slideEndsMs)
                {
                    if (Math.Abs(roundedMs - endMs) < 4)
                    {
                        issues.Add(ArrangementIssues.Make(ArrangementIssueType.AnchorCloseToUnpitchedSlide,
                            "Validation_AnchorCloseToUnpitchedSlide", phraseMs, anchor: source));
                        break;
                    }
                }
            }
        }
    }
}
