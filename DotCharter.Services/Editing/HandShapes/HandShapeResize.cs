using System.Collections.ObjectModel;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.HandShapes;

/// <summary>
///     The resize of hand-shape bars: the span action with the grip rebuilt from the sounds the bar now covers. The
///     timeline's wheel (<c>TimelineWheelAdjuster</c>) and the "set a hand shape's start and end" chart step both build
///     it here, so a bar ends up the same whichever way it was resized.
/// </summary>
public static class HandShapeResize
{
    private const int FallbackStringCount = 6;

    private static int StringCountOf(Arrangement? arrangement) =>
        arrangement?.Tuning is { Length: > 0 } tuning ? tuning.Length : FallbackStringCount;

    /// <summary>
    ///     The action one wheel tick commits. A bar that takes the template of the chord it now covers
    ///     leaves its own private one with no user, and that template leaves in the same node. The removal
    ///     renumbers ids, so the tick that does it is a node of its own and does not merge with the run
    ///     around it. Visible for testing.
    /// </summary>
    public static IChartAction Build(
        ObservableCollection<HandShape> collection, Arrangement? arrangement, IReadOnlyList<HandShape> targets,
        IReadOnlyList<HandShape> oldStates, IReadOnlyList<HandShape> newStates,
        List<ResizeHandShapesAction.GripRewrite> grips, List<ChordTemplate> minted, Action? onPostExecute) =>
        StrandedShapes.Wrap(arrangement, new ResizeHandShapesAction(collection, targets, oldStates, newStates,
            arrangement?.ChordTemplates ?? [], grips, minted, onPostExecute));

    /// <summary>
    ///     Derives each resized bar's new grip and, for a bar that has no
    ///     template at all, mints the one it needs. <paramref name="newStates" />
    ///     is REPOINTED at a minted template, so the span action carries the id
    ///     change and undo takes it back with everything else.
    ///     <para>
    ///         With <paramref name="syncToChords" /> on, a bar whose new span plays exactly one chord's notes
    ///         is repointed at THAT chord's template instead of getting a private copy of the same grip.
    ///         Visible for testing.
    ///     </para>
    /// </summary>
    public static void RebuildGrips(
        IChordNamingPolicy policy, IFingeringGenerationService fingeringService, Arrangement arrangement, bool syncToChords,
        IEnumerable<GuitarNote> notes, IEnumerable<Chord> chords, IEnumerable<HandShape> shapes,
        IReadOnlyList<HandShape> targets, IReadOnlyList<HandShape> newStates,
        List<ResizeHandShapesAction.GripRewrite> grips, List<ChordTemplate> minted)
    {
        var stringCount = StringCountOf(arrangement);

        for (var i = 0; i < targets.Count; i++)
        {
            var shape = targets[i];
            var next = newStates[i];
            var current = arrangement.FindChordTemplate(shape.TemplateId);

            if (current != null && (current.IsPinned || shape.GetGhostMask(current) != 0)) continue;

            // A note the grip cannot play (the same string at another fret, a stretch past one
            // hand) leaves the grip alone: the bar grows, the grip stays.
            var covered = HandShapeGripFit.SoundsIn(notes, chords, next.Position, next.EndPosition).ToList();
            if (HandShapeGripFit.Grow(new Dictionary<int, int>(), covered) == null) continue;

            var owned = shape.TemplateId < 0 ||
                        (HandShapeAutoTemplate.OwnsItsTemplateAlone(shape, chords, shapes) &&
                         HandShapeAutoTemplate.OwnsItsTemplateAloneInArrangement(shape, arrangement));
            if (!owned)
            {
                if (current != null)
                    GrowSharedGrip(policy, fingeringService, arrangement, current, covered, next, stringCount, minted);
                continue;
            }

            var seed = fingeringService.BuildTemplateForRange(arrangement, notes, chords,
                next.Position, next.EndPosition);

            if (syncToChords && seed != null &&
                ChordHandShapeSync.TemplateOfChordPlaying(arrangement, chords, next.Position, next.EndPosition, seed)
                    is { } playing)
            {
                next.TemplateId = playing.Id;
                continue;
            }

            var rebuilt = ArrangementFingeringStyle.RebuildHandShapeGrip(arrangement, current, seed, stringCount);
            if (rebuilt == null) continue;

            if (current != null)
            {
                grips.Add(new ResizeHandShapesAction.GripRewrite(current, current.Clone(), rebuilt));
                continue;
            }

            // No template yet — one mint for the whole gesture, because every
            // later tick finds the bar owning the template this one created.
            rebuilt.Id = fingeringService.NextTemplateId(arrangement) + minted.Count;
            minted.Add(rebuilt);
            next.TemplateId = rebuilt.Id;
        }
    }

    /// <summary>
    ///     A bar on a SHARED grip grown over a note that grip does not hold yet (an imported
    ///     arpeggio bar ending one note early). The shared template is never edited: the grown grip
    ///     resolves to a plain template with those frets, or is minted, and the bar is repointed —
    ///     inside the same resize action, so it is one undo step with the length. A bar that only
    ///     shrinks, or covers nothing new, keeps its grip.
    /// </summary>
    private static void GrowSharedGrip(IChordNamingPolicy policy, IFingeringGenerationService fingeringService, Arrangement arrangement,
        ChordTemplate current, List<(int StringIndex, int Fret)> covered, HandShape next, int stringCount,
        List<ChordTemplate> minted)
    {
        if (HandShapeGripFit.Grow(current.Frets, covered) is not { } frets || frets.Count == current.Frets.Count) return;
        var rebuilt = ArrangementFingeringStyle.RebuildHandShapeGrip(arrangement, current,
            new ChordTemplate { Frets = frets }, stringCount);
        if (rebuilt == null) return;

        // Resolve by FRETS within the grip's own arpeggio flavour, so a resize of an arpeggio grip
        // reuses its twin instead of minting a template per gesture.
        var flavour = ArpeggioFlavour.Of(current);
        var resolved = minted.FirstOrDefault(t => flavour.Matches(t) && t.HasFrets(frets)) ??
                       ChordTemplateResolver.FindByShape(arrangement, frets, flavour);
        if (resolved != null)
        {
            next.TemplateId = resolved.Id;
            return;
        }

        // The grown grip holds other frets, so it takes the name suggested for them, not the old grip's.
        rebuilt.Name = NewChordNames.For(policy, arrangement, rebuilt.Frets);
        rebuilt.Id = fingeringService.NextTemplateId(arrangement) + minted.Count;
        minted.Add(rebuilt);
        next.TemplateId = rebuilt.Id;
    }
}
