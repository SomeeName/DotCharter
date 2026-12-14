using DotCharter.Services.State;
using Chord = DotCharter.Core.Domain.Guitar.Chord;
using FretAnchor = DotCharter.Core.Domain.Events.FretAnchor;
using GuitarNote = DotCharter.Core.Domain.Guitar.GuitarNote;

namespace DotCharter.Services.Editing.Sync;

/// <summary>What a sync did, or would do.</summary>
/// <param name="SharedSounds">Sounds the two arrangements play identically.</param>
/// <param name="SoundsChanged">…of those, how many the target did not already match.</param>
/// <param name="HandShapes">Hand shapes copied across.</param>
/// <param name="Anchors">FHP anchors copied across.</param>
/// <param name="Templates">Chord templates minted in the target to carry a copied grip.</param>
public sealed record ArrangementSyncSummary(
    int SharedSounds, int SoundsChanged, int HandShapes, int Anchors, int Templates)
{
    public static readonly ArrangementSyncSummary Empty = new(0, 0, 0, 0, 0);

    public bool WouldChangeAnything =>
        SoundsChanged > 0 || HandShapes > 0 || Anchors > 0 || RuleFingerings > 0 || RuleHandShapes > 0 || RuleAnchors > 0;

    /// <summary>
    ///     True when the pair differs in string count or tuning and sounds were matched by
    ///     pitch and fret; <see cref="SoundsChanged" /> then counts chord fingerings.
    /// </summary>
    public bool ByPitch { get; init; }

    /// <summary>Source sounds the target plays differently or not at all (pitch matching only).</summary>
    public int UnmatchedSounds { get; init; }

    /// <summary>
    ///     Source sounds skipped because the two arrangements have a different capo and the sound uses an open string
    ///     (or a fret on the capo) in one of them, so it sounds a different pitch there.
    /// </summary>
    public int OpenStringsSkipped { get; init; }

    /// <summary>Source hand shapes that stay behind because the target plays their span differently.</summary>
    public int HandShapesLeft { get; init; }

    /// <summary>Source fret-hand positions that stay behind because the target plays their span differently.</summary>
    public int AnchorsLeft { get; init; }

    /// <summary>Re-voiced chord mappings learned from the pair (source pitch set → target voicing).</summary>
    public int RuleMappings { get; init; }

    /// <summary>Target chords repointed at the fingering authored on another occurrence of their mapping.</summary>
    public int RuleFingerings { get; init; }

    /// <summary>Target hand shapes given the grip authored on another occurrence of their mapping.</summary>
    public int RuleHandShapes { get; init; }

    /// <summary>Target fret-hand positions given the fret authored on another occurrence of their mapping.</summary>
    public int RuleAnchors { get; init; }

    /// <summary>Mapping and kind pairs left alone because their authored variants disagree.</summary>
    public int RuleConflicts { get; init; }
}

/// <summary>
///     Carries the charting work done on one arrangement over to another,
///     wherever the two actually play the same thing.
///     <para>
///         A Lead chart is usually Lead AND rhythm parts — the same riff is in
///         both arrangements, note for note — so every fret-hand position, every
///         fingering and every hand shape gets authored twice. This does the
///         second pass.
///     </para>
///     <para>
///         The unit is the SOUND, never the measure. A note matches on
///         (position, string, fret) and a chord on (position, its exact set of
///         string→fret pairs); anything the target does not play identically is
///         left completely alone. That is what keeps a Lead-only lick — the slide
///         chord at the end of a bar the two otherwise share — out of the Rhythm
///         chart while the rest of that bar comes across.
///     </para>
///     <para>
///         When the two differ in string count or tuning (a 7-string and its
///         6-string twin), a string index means nothing across the pair and
///         <see cref="ArrangementPitchSync" /> matches by pitch and fret instead.
///     </para>
///     <para>
///         A different capo is allowed: frets are absolute, so a fretted note is the same
///         pitch and the same hand on both. A sound on an open string (or on the capo fret)
///         rings at the capo instead, so it is skipped and counted
///         (<see cref="ArrangementSyncSummary.OpenStringsSkipped" />), and an anchor on or
///         below the target's capo stays behind.
///     </para>
/// </summary>
public static class ArrangementSoundSync
{
    /// <summary>What <see cref="Apply" /> would do, without touching anything.</summary>
    public static ArrangementSyncSummary Preview(Arrangement? source, Arrangement? target,
        ArrangementSyncOptions? options = null) =>
        Run(source, target, options ?? ArrangementSyncOptions.Everything, apply: false);

    /// <summary>
    ///     Copies the source's expression onto every sound the target plays
    ///     identically, then the hand shapes and anchors that govern only shared
    ///     ground. OVERWRITES: a shared sound the target had charted differently
    ///     takes the source's answer. <paramref name="options" /> pick which kinds of work are copied and over which
    ///     range; left out, everything over the whole song.
    /// </summary>
    public static ArrangementSyncSummary Apply(Arrangement? source, Arrangement? target,
        ArrangementSyncOptions? options = null) =>
        Run(source, target, options ?? ArrangementSyncOptions.Everything, apply: true);

    private static ArrangementSyncSummary Run(Arrangement? source, Arrangement? target, ArrangementSyncOptions options,
        bool apply)
    {
        if (source == null || target == null || ReferenceEquals(source, target))
            return ArrangementSyncSummary.Empty;

        // The HARDEST level is the whole song and where charting happens; the
        // easier levels are generated FROM it, so syncing them would be writing
        // into derived data (the caller regenerates them, see SyncArrangement).
        var sourceLevel = ChartLevels.Hardest(source);
        var targetLevel = ChartLevels.Hardest(target);
        if (sourceLevel == null || targetLevel == null) return ArrangementSyncSummary.Empty;

        var strings = ArrangementStringMap.Between(source, target);
        if (!strings.IsIdentity)
            return ArrangementPitchSync.Run(source, target, sourceLevel, targetLevel, strings, options, apply);

        var targetNotes = new Dictionary<string, GuitarNote>(StringComparer.Ordinal);
        foreach (var note in targetLevel.Notes) targetNotes.TryAdd(KeyOf(note), note);

        var targetChords = new Dictionary<string, Chord>(StringComparer.Ordinal);
        foreach (var chord in targetLevel.Chords) targetChords.TryAdd(KeyOf(chord), chord);

        var shared = 0;
        var changed = 0;
        var openSkipped = 0;
        var minted = new List<ChordTemplate>();
        // Positions the two arrangements agree on, which is what decides whether
        // a hand shape or an anchor may travel.
        var sharedPositions = new HashSet<FractionalPosition>();
        var sourceSharedPositions = new HashSet<FractionalPosition>();

        foreach (var note in sourceLevel.Notes)
        {
            if (!targetNotes.TryGetValue(KeyOf(note), out var twin)) continue;
            // A different capo: an open string sounds a different pitch on the other neck.
            if (strings.OpenUnderDifferentCapo(note.Fret))
            {
                openSkipped++;
                continue;
            }

            shared++;
            sharedPositions.Add(twin.Position);
            sourceSharedPositions.Add(note.Position);
            if (!options.Covers(note.Position) || !CopyNote(note, twin, options, apply)) continue;
            changed++;
        }

        foreach (var chord in sourceLevel.Chords)
        {
            if (!targetChords.TryGetValue(KeyOf(chord), out var twin)) continue;
            if (chord.ChordNotes.Any(n => strings.OpenUnderDifferentCapo(n.Fret)))
            {
                openSkipped++;
                continue;
            }

            shared++;
            sharedPositions.Add(twin.Position);
            sourceSharedPositions.Add(chord.Position);

            if (!options.Covers(chord.Position)) continue;
            if (CopyChord(source, target, chord, twin, options, minted, apply)) changed++;
        }

        var handShapes = options.Copies(ArrangementSyncFeatures.HandShapes)
            ? SyncHandShapes(source, target, sourceLevel, targetLevel, sourceSharedPositions, minted, options, apply)
            : 0;
        var (anchors, anchorsLeft) = options.Copies(ArrangementSyncFeatures.Anchors)
            ? SyncAnchors(sourceLevel, targetLevel, sharedPositions, strings, options, apply)
            : (0, 0);

        if (apply)
        {
            foreach (var template in minted)
            {
                if (!ChordTemplateCollectionOps.ContainsInstance(target.ChordTemplates, template))
                    target.ChordTemplates.Add(template);
            }
        }

        return new ArrangementSyncSummary(shared, changed, handShapes, anchors, minted.Count)
        {
            OpenStringsSkipped = openSkipped, AnchorsLeft = anchorsLeft
        };
    }

    /// <summary>
    ///     Copies what <paramref name="options" /> pick of a shared note onto its twin: the techniques (everything the
    ///     note carries but its finger) and / or the finger. True when the twin changes (or would).
    /// </summary>
    private static bool CopyNote(GuitarNote note, GuitarNote twin, ArrangementSyncOptions options, bool apply)
    {
        var fingers = options.Copies(ArrangementSyncFeatures.Fingerings);
        var techniques = options.Copies(ArrangementSyncFeatures.Techniques);
        var candidate = twin.Clone();
        if (techniques)
        {
            var finger = candidate.LeftHandFinger;
            candidate.CopyFrom(note);
            if (!fingers) candidate.LeftHandFinger = finger;
        }
        else if (fingers)
        {
            candidate.LeftHandFinger = note.LeftHandFinger;
        }

        if (ChartActionStateComparer.GuitarNotesEqual(candidate, twin)) return false;
        if (apply) twin.CopyFrom(candidate);
        return true;
    }

    /// <summary>
    ///     Copies what <paramref name="options" /> pick of a shared chord onto its twin: the techniques (everything but
    ///     the grip) and / or the fingering (the grip, found or minted in the target). True when the twin changes (or
    ///     would).
    ///     <para>
    ///         TemplateId is arrangement-LOCAL: id 7 in Lead is a different grip from id 7 in Rhythm, so a copied id has
    ///         to be resolved into the target by SHAPE. Doing it even when nothing else differed is what carries a
    ///         fingering-only edit across.
    ///     </para>
    /// </summary>
    private static bool CopyChord(Arrangement source, Arrangement target, Chord chord, Chord twin,
        ArrangementSyncOptions options, List<ChordTemplate> minted, bool apply)
    {
        var templateId = twin.TemplateId;
        if (options.Copies(ArrangementSyncFeatures.Fingerings))
        {
            // A source chord with no grip leaves the twin with none, as a whole copy always did.
            templateId = chord.TemplateId < 0 ? -1
                : ResolveTemplate(source, target, chord.TemplateId, minted)?.Id ?? twin.TemplateId;
        }

        var candidate = twin.Clone();
        if (options.Copies(ArrangementSyncFeatures.Techniques)) candidate.CopyFrom(chord);
        candidate.TemplateId = templateId;
        var differs = !ChartActionStateComparer.ChordsEqual(candidate, twin);
        if (apply && differs) twin.CopyFrom(candidate);
        return differs;
    }

    /// <summary>
    ///     A hand shape travels only when EVERY sound under it in the source is
    ///     shared. A bar that covers even one sound the target does not play
    ///     would declare a string the target never sounds — which is the exact
    ///     shape of the Lead-only slide chord this is written to protect.
    /// </summary>
    private static int SyncHandShapes(
        Arrangement source, Arrangement target, ChartLevel sourceLevel, ChartLevel targetLevel,
        HashSet<FractionalPosition> sourceSharedPositions, List<ChordTemplate> minted, ArrangementSyncOptions options,
        bool apply)
    {
        var copied = 0;

        foreach (var shape in sourceLevel.HandShapes.OrderBy(h => h.Position))
        {
            if (!InRange(targetLevel, shape, options)) continue;
            var covered = 0;
            var allShared = true;
            foreach (var position in PositionsIn(sourceLevel, shape.Position, shape.EndPosition))
            {
                covered++;
                if (sourceSharedPositions.Contains(position)) continue;
                allShared = false;
                break;
            }

            if (covered == 0 || !allShared) continue;
            copied++;
            if (!apply) continue;

            // Overwrite: whatever the target had over this span goes, so the two
            // never end up with overlapping bars.
            var doomed = targetLevel.HandShapes
                .Where(h => h.Position < shape.EndPosition && h.EndPosition > shape.Position)
                .ToList();
            foreach (var h in doomed) targetLevel.HandShapes.Remove(h);

            var resolved = ResolveTemplate(source, target, shape.TemplateId, minted);
            var copy = shape.Clone();
            copy.TemplateId = resolved?.Id ?? -1;
            targetLevel.HandShapes.Add(copy);
        }

        if (apply && copied > 0)
        {
            var ordered = targetLevel.HandShapes.OrderBy(h => h.Position).ToList();
            targetLevel.HandShapes.Clear();
            foreach (var h in ordered) targetLevel.HandShapes.Add(h);
        }

        return copied;
    }

    /// <summary>
    ///     An anchor travels when the target has at least one shared sound in the
    ///     region it governs — its own position up to the next source anchor.
    ///     An anchor over ground the target does not play says nothing there, and
    ///     copying it would move a hand that is not playing. Under a different capo, an anchor
    ///     on or below the target's capo stays behind: the target's hand cannot go there.
    /// </summary>
    private static (int Copied, int Left) SyncAnchors(
        ChartLevel sourceLevel, ChartLevel targetLevel,
        HashSet<FractionalPosition> sharedPositions, ArrangementStringMap strings, ArrangementSyncOptions options,
        bool apply)
    {
        var copied = 0;
        var left = 0;
        var ordered = sourceLevel.Anchors.OrderBy(a => a.Position).ToList();

        for (var i = 0; i < ordered.Count; i++)
        {
            var anchor = ordered[i];
            if (!options.Covers(anchor.Position)) continue;
            var regionEnd = i + 1 < ordered.Count ? ordered[i + 1].Position : (FractionalPosition?)null;

            var governsSharedGround = sharedPositions.Any(p =>
                p >= anchor.Position && (regionEnd == null || p < regionEnd.Value));
            if (!governsSharedGround) continue;
            if (!strings.AnchorFitsTarget(anchor.Fret))
            {
                left++;
                continue;
            }

            copied++;
            if (!apply) continue;

            // One beat holds ONE fret-hand position — same rule the highway's
            // anchor collision enforces.
            var doomed = targetLevel.Anchors.Where(a => a.Position == anchor.Position).ToList();
            foreach (var a in doomed) targetLevel.Anchors.Remove(a);

            targetLevel.Anchors.Add(new FretAnchor(anchor.Position, anchor.Fret, anchor.Width));
        }

        if (apply && copied > 0)
        {
            var sorted = targetLevel.Anchors.OrderBy(a => a.Position).ToList();
            targetLevel.Anchors.Clear();
            foreach (var a in sorted) targetLevel.Anchors.Add(a);
        }

        return (copied, left);
    }

    /// <summary>
    ///     Finds or mints the target-arrangement template for the grip
    ///     <paramref name="sourceTemplateId" /> names in the source — and carries
    ///     the source's FINGERING onto it.
    ///     <para>
    ///         The fingering is the point: the same grip is played with the same
    ///         fingers, which is the rule the auto-fingering propagation already
    ///         follows, and re-deriving it in the target would throw away exactly
    ///         the hand-authored answer this is here to copy.
    ///     </para>
    /// </summary>
    private static ChordTemplate? ResolveTemplate(
        Arrangement source, Arrangement target, int sourceTemplateId, IList<ChordTemplate> minted)
    {
        if (sourceTemplateId < 0) return null;
        var sourceTemplate = source.FindChordTemplate(sourceTemplateId);
        if (sourceTemplate == null) return null;

        // Sync carries the authored grip, not just its frets. Never overwrite a
        // same-fret target template: its other users are outside this edit.
        foreach (var candidate in target.ChordTemplates.Concat(minted))
        {
            if (sourceTemplate.Equals(candidate) && sourceTemplate.Unnamed == candidate.Unnamed &&
                sourceTemplate.Pinned == candidate.Pinned && sourceTemplate.FollowedFingering == candidate.FollowedFingering)
            {
                return candidate;
            }
        }

        var resolved = sourceTemplate.Clone();
        resolved.Id = target.ChordTemplates.Concat(minted).Select(t => t.Id).DefaultIfEmpty(-1).Max() + 1;
        minted.Add(resolved);
        return resolved;
    }

    /// <summary>
    ///     True when copying <paramref name="shape" /> stays inside the range: the bar lies wholly in it and so does
    ///     every bar of <paramref name="targetLevel" /> it would replace.
    /// </summary>
    internal static bool InRange(ChartLevel targetLevel, HandShape shape, ArrangementSyncOptions options) =>
        options.CoversSpan(shape.Position, shape.EndPosition) && targetLevel.HandShapes
            .Where(h => h.Position < shape.EndPosition && h.EndPosition > shape.Position)
            .All(h => options.CoversSpan(h.Position, h.EndPosition));

    /// <summary>Every note and chord position of <paramref name="level" /> in [start, end).</summary>
    internal static IEnumerable<FractionalPosition> PositionsIn(
        ChartLevel level, FractionalPosition start, FractionalPosition end)
    {
        foreach (var note in level.Notes)
        {
            if (note.Position >= start && note.Position < end)
                yield return note.Position;
        }

        foreach (var chord in level.Chords)
        {
            if (chord.Position >= start && chord.Position < end)
                yield return chord.Position;
        }
    }

    /// <summary>
    ///     A sound's identity for matching: WHAT IS PLAYED, nothing else. Notes
    ///     and chords never cross-match — a single note and a one-note chord are
    ///     different objects in RS-XML and in the editor.
    /// </summary>
    private static string KeyOf(GuitarNote note) => $"n|{note.Position}|{note.StringIndex}:{note.Fret}";

    private static string KeyOf(Chord chord)
    {
        var shape = string.Join(",", chord.ChordNotes
            .OrderBy(n => n.StringIndex)
            .Select(n => $"{n.StringIndex}:{n.Fret}"));
        return $"c|{chord.Position}|{shape}";
    }
}
