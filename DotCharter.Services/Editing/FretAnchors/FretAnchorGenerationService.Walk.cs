// The anchor walk: GenerateAnchors' per-position state and its three priority steps (P1, P2, P0/P3-P6).
namespace DotCharter.Services.Editing.FretAnchors;

public sealed partial class FretAnchorGenerationService
{
    /// <summary>The forward walk's state over one level's candidate positions.</summary>
    private sealed class AnchorWalk
    {
        /// <summary>
        ///     Slide destinations queued during the walk. Value is the signed
        ///     shift to apply against whatever the source anchor was at slide
        ///     emission time; we resolve it to an absolute root when we reach
        ///     the destination position.
        /// </summary>
        public Dictionary<FractionalPosition, int> PendingSlides { get; } = [];

        public Dictionary<FractionalPosition, AnchorHint> Hints { get; } = [];

        /// <summary>Slide landings (the slide MOVES the hand) and bass octave roots: no
        /// post-pass may drop or shift these anchors.</summary>
        public HashSet<FractionalPosition> Pinned { get; } = [];

        public AnchorHint? Current;

        /// <summary>
        ///     The OPEN GROUP the struck-note walk is accumulating: the position its
        ///     anchor was written to, and the highest fret actually PLAYED since it
        ///     opened (<see cref="GroupHigh" />). Both are needed to let the group's root
        ///     DESCEND retroactively (see TryDescendGroup). Null position = no descendable
        ///     group is open (a handshape lock or a slide destination owns the current anchor).
        /// </summary>
        public FractionalPosition? GroupPos;

        public int GroupHigh;

        /// <summary>
        ///     Where the walk last planted because a note did not fit (P3-P5), and the
        ///     fret it moved DOWN from when that move was one fret (null otherwise).
        ///     <see cref="HoldsLanding" /> reads both.
        /// </summary>
        public FractionalPosition? PlantedAt;

        public int? OneFretDipFrom;

        /// <summary>The shape whose free double stop the hand plays from where it already
        /// is (CanHoldFreeShape); null when no shape is being held.</summary>
        public FractionalPosition? HeldShapeStart;
    }

    /// <summary>Walks every candidate position once, highest priority rule first.</summary>
    private AnchorWalk Walk(List<FractionalPosition> allPositions)
    {
        var walk = new AnchorWalk();
        foreach (var position in allPositions)
        {
            if (FindActiveHandShape(position) is { } shape)
                StepHandShape(walk, position, shape);
            else if (walk.PendingSlides.TryGetValue(position, out var forcedRoot))
                StepSlideDestination(walk, position, forcedRoot);
            else
                StepStruck(walk, position);
        }

        return walk;
    }

    /// <summary>P1: Handshape lock.</summary>
    private void StepHandShape(AnchorWalk walk, FractionalPosition position,
        (FractionalPosition Start, FractionalPosition End) shape)
    {
        var isStart = position == shape.Start;

        // If shape has no precomputed root (all-open-string chord,
        // for instance), inherit current anchor — don't force fret=1.
        var shapeTrace = _handShapeRootTrace != null &&
                         _handShapeRootTrace.TryGetValue(shape.Start, out var st)
            ? st
            : new AnchorRuleTrace(AnchorRule.P1HandShapeInferred, RootSource.Unknown);
        if (!_handShapeStartRoot.TryGetValue(shape.Start, out var shapeRoot))
        {
            var inferred = ComputeRequiredRoot(GetFrettedSoundsAt(position));
            if (inferred.HasValue)
            {
                shapeRoot = inferred.Value;
                shapeTrace = new AnchorRuleTrace(AnchorRule.P1HandShapeInferred, _lastRootSource);
            }
            else if (walk.Current.HasValue)
            {
                // Inherit — no emit, no change.
                if (isStart) SeedOutboundSlides(position, walk.Current.Value, walk.PendingSlides);
                return;
            }
            else
            {
                shapeRoot = MinAnchorFret;
                shapeTrace = new AnchorRuleTrace(AnchorRule.P1HandShapeInferred, RootSource.Floor);
            }
        }

        var shapeHint = new AnchorHint(ClampRoot(shapeRoot, HandModel.HandWidth),
            ComputeHandShapeWidth(shape, shapeRoot));

        // A held shape keeps the anchor in force for its whole length.
        if (walk.HeldShapeStart == shape.Start && walk.Current.HasValue)
        {
            walk.GroupPos = null;
            SeedOutboundSlides(position, walk.Current.Value, walk.PendingSlides);
            return;
        }

        if (isStart && CanHoldFreeShape(shape, walk.Current, shapeHint))
        {
            walk.HeldShapeStart = shape.Start;
            RuleTrace?[position] = new AnchorRuleTrace(AnchorRule.P1HeldFreeChord, RootSource.Held);
            walk.GroupPos = null;
            SeedOutboundSlides(position, walk.Current!.Value, walk.PendingSlides);
            return;
        }

        if (isStart && walk.Current != shapeHint)
        {
            walk.Hints[position] = shapeHint;
            RuleTrace?[position] = shapeTrace;
        }

        walk.Current = shapeHint;

        // A locked shape owns its root; the walk may not lower it later.
        walk.GroupPos = null;

        // Slide sources inside a handshape still seed destinations.
        SeedOutboundSlides(position, shapeHint, walk.PendingSlides);
    }

    /// <summary>P2: Slide destination.</summary>
    private void StepSlideDestination(AnchorWalk walk, FractionalPosition position, int forcedRoot)
    {
        var destRoot = ClampRoot(forcedRoot, HandModel.HandWidth);
        var destHint = new AnchorHint(destRoot, ComputeBaseWidth(destRoot, position));
        if (walk.Current != destHint)
        {
            walk.Hints[position] = destHint;
            walk.Pinned.Add(position);
            RuleTrace?[position] = new AnchorRuleTrace(AnchorRule.P2SlideDestination, RootSource.Unknown);
        }

        walk.Current = destHint;

        // The slide LANDS the hand here; the landing anchor opens its
        // own group so a following low note can still pull it down.
        walk.GroupPos = walk.Hints.ContainsKey(position) ? position : null;
        walk.GroupHigh = GroupHighOf(destHint, GetFrettedSoundsAt(position));

        SeedOutboundSlides(position, destHint, walk.PendingSlides);
    }

    /// <summary>P3–P5: Struck-note resolution, with the bass octave root (P0) and abandonment (P6).</summary>
    private void StepStruck(AnchorWalk walk, FractionalPosition position)
    {
        var struck = GetFrettedSoundsAt(position);
        if (struck.Count == 0)
            // Bare position (reached only via slide destination or user
            // range). Already covered by P2 when applicable.
            return;

        // P2: a slide into a shape whose anchor is decided starts on the finger that lands.
        if (SlideIntoShapeAnchor(position, struck, walk.Current) is { } slideStart)
        {
            walk.Hints[position] = slideStart;
            walk.Pinned.Add(position);
            RuleTrace?[position] = new AnchorRuleTrace(AnchorRule.P2SlideIntoShape, RootSource.Unknown);
            walk.Current = slideStart;
            walk.GroupPos = null;
            SeedOutboundSlides(position, slideStart, walk.PendingSlides);
            return;
        }

        var need = ComputeAnchorForStruck(struck, position);
        var needSource = _lastRootSource;

        // P0 (bass): an octave figure's root takes the index finger,
        // so the anchor moves ONTO it here even when the hand in force
        // already reaches it — and it is planted, never a group descend.
        var octaveRoot = struck.Count == 1 && _octaveStarts.Contains(position) && need.AnchorFret == struck[0].Fret;

        // Hold the current anchor only if it covers this position AND
        // the required root matches. Exact-root match guards against
        // letting a [5..8] window absorb a finger-1-on-6 chord.
        if (!AnchorCovers(walk.Current, need, struck, position) ||
            octaveRoot && walk.Current!.Value.AnchorFret != need.AnchorFret)
        {
            // The hand may still be planted where it was — this note just
            // reaches BELOW the anchor's base. A charter answers that by
            // moving the anchor of the group ALREADY IN PROGRESS down, not
            // by planting a second one here (see TryDescendGroup).
            if (!octaveRoot && TryDescendGroup(walk.Hints, walk.GroupPos, position, ref walk.Current,
                    ref walk.GroupHigh, need, struck))
            {
                SeedOutboundSlides(position, walk.Current!.Value, walk.PendingSlides);
                return;
            }

            var landedLow = BassLandingAnchor(walk, position, struck, octaveRoot, ref need);
            walk.OneFretDipFrom = landedLow || walk.Current?.AnchorFret == need.AnchorFret + 1 ? need.AnchorFret + 1 : null;
            walk.PlantedAt = position;
            walk.Hints[position] = need;
            RuleTrace?[position] = octaveRoot
                ? new AnchorRuleTrace(AnchorRule.P0OctaveRoot, RootSource.LowestFret)
                : new AnchorRuleTrace(
                    needSource == RootSource.RunMin ? AnchorRule.P3RunMin : AnchorRule.P4P5StruckWalk,
                    needSource);
            walk.Current = need;
            // An octave root's anchor is final: no later note descends it,
            // and the post-passes may not drop or move it (pinned).
            walk.GroupPos = octaveRoot ? null : position;
            walk.GroupHigh = GroupHighOf(need, struck);
            if (octaveRoot) walk.Pinned.Add(position);
        }
        else if (ComputeHardRoot(struck) is null &&
                 AbandonmentRoot(position, walk.Current!.Value.AnchorFret) is { } abandonRoot &&
                 !(_bassArrangement && HoldsLanding(walk, position, struck, abandonRoot)))
        {
            // The window [root, root+3] still fits this note, so the plain
            // walk would HOLD — but the fret hand has demonstrably left the
            // low position (every one of the next N struck notes
            // plays above the current anchor), so re-plant the box upward
            // onto the frets actually in use. Without this the anchor sticks
            // at the low-water mark of a phrase that has climbed and
            // stabilised — the dominant bass FHP error, +18pp on the EOF
            // corpus. Guitar looks much further ahead (HandAbandonment.GuitarHold),
            // so an arpeggio that comes back down within a phrase keeps its
            // one anchor. An explicit finger-1/barre root (ComputeHardRoot)
            // still wins, so authored fingering is never overridden.
            var abandonHint = new AnchorHint(abandonRoot, HandModel.HandWidth);
            walk.Hints[position] = abandonHint;
            RuleTrace?[position] = new AnchorRuleTrace(AnchorRule.P6Abandonment, RootSource.LowestFret);
            walk.Current = abandonHint;
            walk.GroupPos = position;
            walk.GroupHigh = GroupHighOf(abandonHint, struck);
        }
        else
        {
            // The anchor held — this note joins the open group, so it raises
            // the group's played ceiling for any later descend.
            if (walk.GroupPos.HasValue)
                walk.GroupHigh = Math.Max(walk.GroupHigh, GroupHighOf(walk.Current!.Value, struck));
        }

        SeedOutboundSlides(position, walk.Current!.Value, walk.PendingSlides);
    }

    /// <summary>
    ///     Bass: a plant well above the hand lands once on the box that holds the next
    ///     notes too (9 9 8 7 6 7 is one position at 6, not 7 then 6). True when
    ///     <paramref name="need" /> was lowered.
    /// </summary>
    private bool BassLandingAnchor(AnchorWalk walk, FractionalPosition position, List<SoundAtPosition> struck,
        bool octaveRoot, ref AnchorHint need)
    {
        if (!_bassArrangement || octaveRoot || walk.Current is not { } held ||
            held.AnchorFret + HandAbandonment.BassStayReach >= need.AnchorFret || ComputeHardRoot(struck) is not null ||
            !_struckOrdinal.TryGetValue(position, out var ordinal) ||
            HandAbandonment.LandingRoot(this, ordinal, need.AnchorFret) is not { } landingRoot ||
            ClampRoot(landingRoot, need.Width) != landingRoot)
        {
            return false;
        }

        need = new AnchorHint(landingRoot, Math.Max(need.Width, struck.Max(s => s.Fret) - landingRoot + 1));
        return true;
    }

    /// <summary>
    ///     Bass: the hand stays where the walk just moved it, rather than re-planting
    ///     (P6) at once. Two cases, both "move on the note that leaves the
    ///     position, then keep it while the notes fit":
    ///     <list type="bullet">
    ///         <item>the note straight after a move, when it plays within
    ///         <see cref="HandAbandonment.BassStayReach" /> of where the hand landed: a
    ///         climb 5 7 9 11 13 forced to 9 plays 11 from there and moves again for 13;</item>
    ///         <item>a move one fret down (7 to 6) is not taken straight back up to the
    ///         fret it left while the open group is still the one that move opened: 9 8 7
    ///         6 7 7 9 keeps 6, which reaches every note after it.</item>
    ///     </list>
    ///     Bass FHP on the chart-style floor fixture: 1,004 with the landing look-ahead
    ///     alone, 1,003 with these too (1,003 without either); the dip alone is neutral.
    /// </summary>
    private bool HoldsLanding(AnchorWalk walk, FractionalPosition position, List<SoundAtPosition> struck, int abandonRoot)
    {
        if (walk.PlantedAt is not { } planted || walk.GroupPos != planted) return false;
        if (walk.OneFretDipFrom == abandonRoot) return true;
        return _struckOrdinal.TryGetValue(planted, out var from) && _struckOrdinal.TryGetValue(position, out var here) &&
               here == from + 1 && struck.Max(s => s.Fret) <= walk.Current!.Value.AnchorFret + HandAbandonment.BassStayReach;
    }

    /// <summary>
    ///     A single-note pitched slide that LANDS in a later hand shape whose anchor is decided. The shape's
    ///     anchor wins at the landing (P1 over P2), so when the hand in force would start the slide on another finger
    ///     than the one the shape lands it on (I43), the anchor at the slide START moves so the sliding finger is the
    ///     one that lands: the landing anchor minus the slide distance, or the start fret when that is lower. Null when
    ///     the hand in force already does that, or no legal anchor does.
    /// </summary>
    private AnchorHint? SlideIntoShapeAnchor(FractionalPosition position, IReadOnlyList<SoundAtPosition> struck,
        AnchorHint? current)
    {
        if (struck.Count != 1) return null;
        var slide = struck[0];
        if (slide.SlideTo is not > 0 || slide.UnpitchedSlide || slide.Sustain == FractionalPosition.Zero) return null;
        if (FindActiveHandShape(position + slide.Sustain) is not { } shape || shape.Start <= position) return null;
        if (!_handShapeStartRoot.TryGetValue(shape.Start, out var shapeRoot)) return null;

        var landRoot = ClampRoot(shapeRoot, HandModel.HandWidth);
        var slideTo = slide.SlideTo.Value;
        var landFinger = FingerOf(slideTo, landRoot, ComputeHandShapeWidth(shape, shapeRoot));
        if (current is { } held && FingerOf(slide.Fret, held.AnchorFret, held.Width) == landFinger) return null;

        var root = Math.Min(landRoot - (slideTo - slide.Fret), slide.Fret);
        if (ClampRoot(root, HandModel.HandWidth) != root) return null;
        var hint = new AnchorHint(root, ComputeBaseWidth(root, position));
        return FingerOf(slide.Fret, hint.AnchorFret, hint.Width) == landFinger ? hint : null;
    }

    /// <summary>The finger a fret falls to under an anchor, as the slide-fingering finding (I43) reads it.</summary>
    private static int FingerOf(int fret, int root, int width) => Math.Clamp(1 + (fret - root) - (width - 4), 1, 4);
}
