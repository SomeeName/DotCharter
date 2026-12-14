// Projects notes and chords (active, preview, ghost) into a FrameSnapshot: the per-sound flags, bends and the per-string link-next.
using DotCharter.Rendering.Data.Render;
using BeatMarker = DotCharter.Core.Domain.Events.BeatMarker;
using Chord = DotCharter.Core.Domain.Guitar.Chord;
using GuitarNote = DotCharter.Core.Domain.Guitar.GuitarNote;
using IGuitarSound = DotCharter.Core.Domain.Guitar.IGuitarSound;
using RocksmithMarks = DotCharter.Core.Domain.Guitar.RocksmithMarks;

namespace DotCharter.Rendering.Data;

/// <summary>Fills the note, chord, chord-note and bend arrays of a <see cref="FrameSnapshot" />.
/// One instance per snapshot.</summary>
internal sealed class SnapshotSoundProjector
{
    private readonly SnapshotPositionCache _positions;
    private readonly SnapshotSelectionSets _selection;

    internal SnapshotSoundProjector(SnapshotPositionCache positions, SnapshotSelectionSets selection)
    {
        _positions = positions;
        _selection = selection;
    }

    private NoteFlags GetNoteFlags(IGuitarSound snd, bool isSelected, bool isHovered, bool isAccent, int bendCount,
        bool isLinkedTarget)
    {
        var flags = NoteFlags.None;
        // A pick scrape reads as Rocksmith gets it (RocksmithMarks); PickScrape tells the 2D timeline it is the mark.
        if (snd.SlideTo != null || snd.PickScrape) flags |= NoteFlags.HasSlide;
        if (snd.UnpitchedSlide || snd.PickScrape) flags |= NoteFlags.UnpitchedSlide;
        if (snd.Vibrato) flags |= NoteFlags.Vibrato;
        if (RocksmithMarks.Tremolo(snd)) flags |= NoteFlags.Tremolo;
        if (snd.PickScrape) flags |= NoteFlags.PickScrape;
        if (snd.LinkNext) flags |= NoteFlags.LinkNext;
        if (bendCount > 0) flags |= NoteFlags.HasBends;
        if (isSelected) flags |= NoteFlags.IsSelected;
        if (isHovered) flags |= NoteFlags.IsHovered;
        if (isAccent) flags |= NoteFlags.Accent;
        if (snd.Staccato) flags |= NoteFlags.Staccato;
        if (snd.LeftHandTap) flags |= NoteFlags.LeftHandTap;
        if (isLinkedTarget) flags |= NoteFlags.LinkPrevious;
        return flags;
    }

    internal void UpdateNotes(FrameSnapshot snap, IList<GuitarNote> sourceNotes, int startIdx, int endIdx, ref RenderNote[] targetArray,
        out int targetCount, HashSet<(long timeMs, int stringIdx)> linkedTargets, IList<BeatMarker> beats,
        SnapshotUpdateContext ctx, bool isGhost = false)
    {
        targetCount = endIdx >= startIdx && endIdx >= 0 ? endIdx - startIdx + 1 : 0;
        FrameSnapshot.EnsureCapacity(ref targetArray, targetCount);
        var totalBendsReq = 0;
        for (var i = 0; i < targetCount; i++) totalBendsReq += sourceNotes[startIdx + i].BendValues.Count;
        FrameSnapshot.EnsureCapacity(ref snap.BendValues, snap.BendValueCount + totalBendsReq);
        for (var i = 0; i < targetCount; i++)
        {
            var n = sourceNotes[startIdx + i];
            var bOffset = snap.BendValueCount;
            var noteBends = n.BendValues;
            var bCount = noteBends.Count;
            // Indexed: foreach over ObservableCollection allocates a boxed
            // enumerator per bend-carrying note per frame.
            for (var bi = 0; bi < bCount; bi++)
            {
                var b = noteBends[bi];
                snap.BendValues[snap.BendValueCount++] = new RenderBendValue
                { Time = _positions.Ms(b.Position, beats), Step = (float)b.Step };
            }
            var timeMs = _positions.Ms(n.Position, beats);
            var endMs = _positions.Ms(n.EndPosition, beats);
            var isLinked = !isGhost && linkedTargets.Contains(((long)Math.Round(timeMs), n.StringIndex));

            var isSelected = !isGhost && _selection.Notes.Contains(n);
            var isHovered = !isGhost && ctx.HoveredNote == n;

            var flags = GetNoteFlags(n, isSelected, isHovered, RocksmithMarks.Accent(n), bCount, isLinked);
            if (n.Accent) flags |= NoteFlags.WrittenAccent;
            if (isGhost) flags |= NoteFlags.IsGhost;

            targetArray[i] = new RenderNote
            {
                Time = timeMs, Sustain = endMs - timeMs, StringIndex = (byte)n.StringIndex,
                Fret = (byte)n.Fret, SlideTo = (byte)(RocksmithMarks.ScrapeLanding(n) ?? n.SlideTo ?? 0),
                Mute = (byte)RocksmithMarks.Mute(n), Hopo = (byte)RocksmithMarks.Hopo(n),
                Harmonic = (byte)n.Harmonic, BassPicking = (byte)n.BassPicking, SlideIn = (byte)n.SlideIn,
                Flags = flags,
                BendOffset = bOffset, BendCount = bCount
            };
        }
    }

    internal void UpdateChords(FrameSnapshot snap, IList<Chord> sourceChords, int startIdx, int endIdx, ref RenderChord[] targetChordArray,
        out int targetChordCount, ref RenderChordNote[] targetNoteArray, out int targetNoteCount,
        HashSet<(long timeMs, int stringIdx)> linkedTargets, IList<BeatMarker> beats, SnapshotUpdateContext ctx,
        bool isGhost = false)
    {
        targetChordCount = endIdx >= startIdx && endIdx >= 0 ? endIdx - startIdx + 1 : 0;
        FrameSnapshot.EnsureCapacity(ref targetChordArray, targetChordCount);
        targetNoteCount = 0;
        var expectedNotes = 0;
        for (var i = 0; i < targetChordCount; i++) expectedNotes += sourceChords[startIdx + i].ChordNotes.Count;
        FrameSnapshot.EnsureCapacity(ref targetNoteArray, expectedNotes);
        var totalBendsReq = 0;
        for (var i = 0; i < targetChordCount; i++)
        {
            var cns = sourceChords[startIdx + i].ChordNotes;
            for (var j = 0; j < cns.Count; j++)
                totalBendsReq += cns[j].BendValues.Count;
        }
        FrameSnapshot.EnsureCapacity(ref snap.BendValues, snap.BendValueCount + totalBendsReq);
        for (var i = 0; i < targetChordCount; i++)
        {
            var c = sourceChords[startIdx + i];
            var cFlags = ChordFlags.None;

            var isSelected = !isGhost && _selection.Chords.Contains(c);
            var isHovered = !isGhost && ctx.HoveredChord == c;

            if (isSelected) cFlags |= ChordFlags.IsSelected;
            if (isHovered) cFlags |= ChordFlags.IsHovered;
            if (RocksmithMarks.Accent(c)) cFlags |= ChordFlags.Accent;
            if (c.SplitIntoNotes) cFlags |= ChordFlags.SplitIntoNotes;
            if (isGhost) cFlags |= ChordFlags.IsGhost;
            if (!isGhost && ctx.RepeatChords.Contains(c)) cFlags |= ChordFlags.Repeat;
            if (!isGhost && ctx.EditTargetChords.Contains(c)) cFlags |= ChordFlags.EditTarget;

            // Cheap linear scan over the WINDOWED handshapes only (HandShapeStart
            // is already extended one back in BuildSnapshot, so the shape that
            // contains the window's left edge is included). Scanning the full
            // collection here was O(visibleChords x totalHandShapes) per frame
            // on large charts. A chord counts as inside the shape when its
            // onset falls within [Position, EndPosition).
            var hsLast = Math.Min(ctx.HandShapeEnd, ctx.ActiveHandShapes.Count - 1);
            for (var hi = Math.Max(0, ctx.HandShapeStart); hi <= hsLast; hi++)
            {
                var hs = ctx.ActiveHandShapes[hi];
                if (c.Position >= hs.Position && c.Position < hs.EndPosition)
                {
                    cFlags |= ChordFlags.InHandShape;
                    break;
                }
            }

            var timeMs = _positions.Ms(c.Position, beats);
            targetChordArray[i] = new RenderChord
            {
                Time = timeMs, TemplateId = c.TemplateId, NoteOffset = targetNoteCount,
                NoteCount = (byte)c.ChordNotes.Count, Flags = cFlags
            };
            var cns2 = c.ChordNotes;
            for (var j = 0; j < cns2.Count; j++)
            {
                var cn = cns2[j];
                var bOffset = snap.BendValueCount;
                var chordNoteBends = cn.BendValues;
                var bCount = chordNoteBends.Count;
                for (var bi = 0; bi < bCount; bi++)
                {
                    var b = chordNoteBends[bi];
                    snap.BendValues[snap.BendValueCount++] = new RenderBendValue
                    { Time = _positions.Ms(b.Position, beats), Step = (float)b.Step };
                }
                var isLinked = !isGhost && linkedTargets.Contains(((long)Math.Round(timeMs), cn.StringIndex));

                // LinkNext is PER STRING (GetNoteFlags reads the chord note's own):
                // in a chord where one string slides on and another is held or
                // re-picked, only the linked string links.
                var noteFlags = GetNoteFlags(cn, isSelected, isHovered, false, bCount, isLinked);
                if (c.Staccato) noteFlags |= NoteFlags.Staccato;
                if (c.Accent) noteFlags |= NoteFlags.WrittenAccent;
                if (isGhost) noteFlags |= NoteFlags.IsGhost;

                // If this chord note links forward to a target that itself
                // carries a sustain-relevant technique, mark the flag so the
                // chord renderer doesn't suppress its connecting sustain.
                // The link target sits at (chordTime + cn.Sustain, sameString).
                if (!isGhost && cn.LinkNext)
                {
                    var endMsForLink = _positions.Ms(c.Position + cn.Sustain, beats);
                    if (ctx.TechniqueOrigins.Contains(((long)Math.Round(endMsForLink), cn.StringIndex)))
                        noteFlags |= NoteFlags.LinkTargetHasTechnique;
                }

                var endMs = _positions.Ms(c.Position + cn.Sustain, beats);
                targetNoteArray[targetNoteCount++] = new RenderChordNote
                {
                    StringIndex = (byte)cn.StringIndex, Fret = (byte)Math.Max(0, cn.Fret), Sustain = endMs - timeMs,
                    Mute = (byte)RocksmithMarks.Mute(cn), Hopo = (byte)RocksmithMarks.Hopo(cn), Harmonic = (byte)cn.Harmonic,
                    BassPicking = (byte)cn.BassPicking, SlideIn = (byte)cn.SlideIn,
                    SlideTo = (byte)(RocksmithMarks.ScrapeLanding(cn) ?? cn.SlideTo ?? 0), Flags = noteFlags, BendOffset = bOffset, BendCount = bCount
                };
            }
        }
    }
}
