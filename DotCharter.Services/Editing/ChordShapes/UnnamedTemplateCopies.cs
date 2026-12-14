using DotCharter.Services.Editing.Improvement;
using DotCharter.Services.Export.Rocksmith;
using DotCharter.Services.Parsing.Xml.Song;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.ChordShapes;

/// <summary>
///     A chord whose repeat an unnamed copy breaks: it and the chord before it play the same grip, one from the
///     named template and one from its unnamed copy, and it would ship as the game's repeat box if both played
///     the same template. <paramref name="Named" /> is the named grip, for the finding's text.
/// </summary>
public readonly record struct BrokenRepeat(ChartLevel Level, Chord Chord, ChordTemplate Named);

/// <summary>
///     Unnamed copies that cost a repeat (finding D113). "Name only the first chord of a hand shape" puts a later
///     chord of a hand shape on an unnamed copy of the named grip, so its name does not show again. That is
///     intended where the chord is not a repeat anyway (a technique, a slide before it, and so on). But the export
///     writes the copy under its own chord id, so a chord that WOULD ship as the game's repeat box is drawn in full
///     instead. Only those chords are flagged; the fix puts each one on the template the chord before it plays,
///     in one undo step, and leaves the intended copies alone.
///     <para>
///         Only EXACT copies count: an empty name and, apart from the name, the same grip in every field the
///         export writes (frets, fingers, ghost gems, the arpeggio, Nop and Fingerless flags;
///         <see cref="ChordTemplate.Equals" />). A pinned copy of an unpinned grip is skipped, so no chord loses
///         its pin.
///     </para>
/// </summary>
public static class UnnamedTemplateCopies
{
    /// <summary>Every chord in <paramref name="arrangement" /> whose repeat an unnamed copy breaks, level by level, in time order.</summary>
    public static List<BrokenRepeat> Find(Arrangement arrangement, IList<BeatMarker> beats)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(beats);
        var byId = new Dictionary<int, ChordTemplate>();
        foreach (var template in arrangement.ChordTemplates) byId.TryAdd(template.Id, template);

        var broken = new List<BrokenRepeat>();
        foreach (var level in arrangement.Levels) broken.AddRange(FindIn(arrangement, level, byId, beats));
        return broken;
    }

    /// <summary>True when <paramref name="copy" /> is <paramref name="named" /> with its name left empty.</summary>
    public static bool IsExactCopy(ChordTemplate copy, ChordTemplate named)
    {
        if (ReferenceEquals(copy, named) || copy.Id == named.Id) return false;
        if (!string.IsNullOrEmpty(copy.Name) || string.IsNullOrEmpty(named.Name)) return false;
        if (copy.Pinned && !named.Pinned) return false;
        var renamed = copy.Clone();
        renamed.Name = named.Name;
        return renamed.Equals(named);
    }

    /// <summary>
    ///     The fix as ONE undo step: each chord whose repeat a copy breaks takes the template of the chord before it,
    ///     so the export writes one chord id for both. Frets and fingers stay. Null when nothing is broken.
    /// </summary>
    public static IChartAction? Fix(Arrangement arrangement, IList<BeatMarker> beats)
    {
        var broken = Find(arrangement, beats);
        if (broken.Count == 0) return null;
        var actions = broken.GroupBy(b => b.Level)
            .Select(g => Retarget(arrangement, g.Key, g.Select(b => b.Chord).ToHashSet(), beats))
            .ToList<IChartAction>();
        actions.Add(new RemoveEmptiedCopies(arrangement, CopiesInUse(arrangement, broken)));
        return new CompositeAction(actions) { LabelKey = ChordShapeEdits.MergeLabelKey };
    }

    // The exact copies a chord of the levels being mended plays now: the only ones the fix can leave empty.
    private static List<ChordTemplate> CopiesInUse(Arrangement arrangement, List<BrokenRepeat> broken)
    {
        var byId = new Dictionary<int, ChordTemplate>();
        foreach (var template in arrangement.ChordTemplates) byId.TryAdd(template.Id, template);
        var ids = broken.Select(b => b.Level).Distinct().SelectMany(l => l.Chords).Select(c => c.TemplateId).ToHashSet();
        return [.. ids.Where(byId.ContainsKey).Select(id => byId[id])
            .Where(t => arrangement.ChordTemplates.Any(named => IsExactCopy(t, named)))];
    }

    /// <summary>
    ///     Runs after the retargeting, in the same undo step: takes out every candidate copy that no chord, hand
    ///     shape or notation-voice chord uses any more (renumbering the ids like the Chord shapes panel's Remove
    ///     unused). A copy still in use, an intended one, stays.
    /// </summary>
    private sealed class RemoveEmptiedCopies(Arrangement arrangement, List<ChordTemplate> candidates) : IChartAction, ILinkPolicyAction
    {
        /// <summary>Linked measures: the removal repoints every placement alike, as DeleteChordShapesAction does.</summary>
        public LinkPolicy LinkPolicy => LinkPolicy.Retain;

        private DeleteChordShapesAction? _delete;

        public void Execute()
        {
            var used = LevelTemplateOrphans.UsedTemplates(arrangement);
            var emptied = candidates.Where(t => !used.Contains(t)).ToList();
            _delete = emptied.Count == 0 ? null : new DeleteChordShapesAction(arrangement, emptied, (Action?)null);
            _delete?.Execute();
        }

        public void Undo()
        {
            _delete?.Undo();
            _delete = null;
        }
    }

    private static IEnumerable<BrokenRepeat> FindIn(Arrangement arrangement, ChartLevel level,
        Dictionary<int, ChordTemplate> byId, IList<BeatMarker> beats)
    {
        var asIs = RepeatChords.Explain(arrangement.ChordTemplates, level.Notes, level.Chords, level.HandShapes, beats);
        var unified = OnNamedGrips(arrangement, level, byId, beats);
        Chord? previous = null;
        foreach (var chord in InExportOrder(level))
        {
            if (previous != null && asIs.TryGetValue(chord, out var verdict) && verdict.Reason == RepeatChordReason.SameGripOtherName
                && unified.Contains(chord) && CopyPair(byId, chord, previous) is { } named)
            {
                yield return new BrokenRepeat(level, chord, named);
            }

            previous = chord;
        }
    }

    // The named grip when one of the two chords plays it and the other plays its exact unnamed copy.
    private static ChordTemplate? CopyPair(Dictionary<int, ChordTemplate> byId, Chord chord, Chord previous)
    {
        if (!byId.TryGetValue(chord.TemplateId, out var mine) || !byId.TryGetValue(previous.TemplateId, out var theirs)) return null;
        if (IsExactCopy(mine, theirs)) return theirs;
        return IsExactCopy(theirs, mine) ? mine : null;
    }

    /// <summary>The chords that would ship as a repeat if every chord on an exact copy played its named grip.</summary>
    private static HashSet<Chord> OnNamedGrips(Arrangement arrangement, ChartLevel level,
        Dictionary<int, ChordTemplate> byId, IList<BeatMarker> beats)
    {
        var namedOf = new Dictionary<int, int>();
        foreach (var copy in arrangement.ChordTemplates)
        {
            var named = arrangement.ChordTemplates.Where(t => IsExactCopy(copy, t)).ToList();
            if (named.Count > 0 && named.All(t => string.Equals(t.Name, named[0].Name, StringComparison.Ordinal)))
                namedOf.TryAdd(copy.Id, named[0].Id);
        }

        var original = new Dictionary<Chord, Chord>(ReferenceEqualityComparer.Instance);
        foreach (var chord in level.Chords)
        {
            var clone = chord.Clone();
            if (byId.ContainsKey(chord.TemplateId) && namedOf.TryGetValue(chord.TemplateId, out var id)) clone.TemplateId = id;
            original[clone] = chord;
        }

        var repeats = RepeatChords.Compute(arrangement.ChordTemplates, level.Notes, [.. original.Keys], level.HandShapes, beats);
        return repeats.Select(c => original[c]).ToHashSet();
    }

    // The order the repeat rule walks: the chords the export writes as chords, by time.
    private static IEnumerable<Chord> InExportOrder(ChartLevel level) =>
        level.Chords.Where(c => !LinkLandingBreakup.IsSplit(c)).OrderBy(c => c.Position);

    private static MutateChordsAction Retarget(Arrangement arrangement, ChartLevel level, HashSet<Chord> broken,
        IList<BeatMarker> beats)
    {
        var repeats = RepeatChords.Compute(arrangement.ChordTemplates, level.Notes, level.Chords, level.HandShapes, beats);
        var targets = new List<Chord>();
        var oldStates = new List<Chord>();
        var newStates = new List<Chord>();
        var (previousId, previousWas) = (-1, -1);
        foreach (var chord in InExportOrder(level))
        {
            var id = chord.TemplateId;
            // In time order: a broken chord takes the template of the chord before it, and a repeat that followed a
            // moved chord moves with it, so mending one repeat never breaks the next.
            var follows = broken.Contains(chord) || (repeats.Contains(chord) && id == previousWas && previousId != previousWas);
            previousWas = id;
            if (follows)
            {
                id = previousId;
                var moved = chord.Clone();
                moved.TemplateId = id;
                targets.Add(chord);
                oldStates.Add(chord.Clone());
                newStates.Add(moved);
            }

            previousId = id;
        }

        return new MutateChordsAction(level.Chords, targets, oldStates, newStates);
    }
}
