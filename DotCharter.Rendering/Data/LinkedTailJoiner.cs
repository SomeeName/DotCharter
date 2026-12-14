// After projection, makes a linked tail JOIN the tail it links into - the carried bend and the vibrato / tremolo ramps.
using DotCharter.Rendering.Data.Render;

namespace DotCharter.Rendering.Data;

/// <summary>Joins each projected linked tail to its target in a <see cref="FrameSnapshot" />.
/// Owns the reused link-target index. One instance per snapshot.</summary>
internal sealed class LinkedTailJoiner
{
    // (rounded start ms, string) of every projected LINK TARGET -> its index: >= 0 a
    // note, < 0 the complement of a chord-note index. Reused frame to frame; Clear()
    // keeps the buckets, so a steady frame allocates nothing.
    private readonly Dictionary<(long TimeMs, int StringIndex), int> _linkTargetIndex = [];

    /// <summary>
    ///     Each tail was drawn on its own, so a link only met its target by luck: a
    ///     plain note tied into a vibrato note started the vibrato mid-swing, and a bend
    ///     tied into a held note dropped back to the string at the link (owner report).
    ///     For every projected sound that links into a projected target, this:
    ///     <list type="bullet">
    ///         <item>carries the sound's final bend into the target
    ///         (<see cref="RenderNote.BendCarry" />): held where the target has no bend
    ///         of its own, moved from where it has — the tie keeps the pitch;</item>
    ///         <item>eases a vibrato / tremolo in on a target whose source lacks it
    ///         (<see cref="NoteFlags.RampIn" />) and out on a source whose target lacks
    ///         it (<see cref="NoteFlags.RampOut" />); two vibrato tails already join,
    ///         because the wobble's phase is absolute time.</item>
    ///     </list>
    ///     Walks notes and chords merged in TIME order, so a chain carries a bend
    ///     through every link. Active notes and chords only — previews and ghosts are
    ///     drawn faint and on their own.
    /// </summary>
    internal void JoinLinkedTails(FrameSnapshot snap)
    {
        _linkTargetIndex.Clear();
        for (var i = 0; i < snap.NoteCount; i++)
        {
            if ((snap.Notes[i].Flags & NoteFlags.LinkPrevious) != 0)
                _linkTargetIndex[((long)Math.Round(snap.Notes[i].Time), snap.Notes[i].StringIndex)] = i;
        }

        for (var c = 0; c < snap.ChordCount; c++)
        {
            var chord = snap.Chords[c];
            for (var k = 0; k < chord.NoteCount; k++)
            {
                var j = chord.NoteOffset + k;
                if ((snap.ChordNotes[j].Flags & NoteFlags.LinkPrevious) != 0)
                    _linkTargetIndex[((long)Math.Round(chord.Time), snap.ChordNotes[j].StringIndex)] = ~j;
            }
        }

        if (_linkTargetIndex.Count == 0) return;

        int ni = 0, ci = 0;
        while (ni < snap.NoteCount || ci < snap.ChordCount)
        {
            if (ci >= snap.ChordCount || (ni < snap.NoteCount && snap.Notes[ni].Time <= snap.Chords[ci].Time))
            {
                ref var n = ref snap.Notes[ni++];
                JoinInto(snap, n.Time, n.Sustain, n.StringIndex, ref n.Flags,
                    EndBend(snap, n.BendOffset, n.BendCount, n.BendCarry));
            }
            else
            {
                var chord = snap.Chords[ci++];
                for (var k = 0; k < chord.NoteCount; k++)
                {
                    ref var cn = ref snap.ChordNotes[chord.NoteOffset + k];
                    JoinInto(snap, chord.Time, cn.Sustain, cn.StringIndex, ref cn.Flags,
                        EndBend(snap, cn.BendOffset, cn.BendCount, cn.BendCarry));
                }
            }
        }
    }

    /// <summary>The bend a tail ends on: its last bend point, else what it carried in.</summary>
    private float EndBend(FrameSnapshot snap, int bendOffset, int bendCount, float carry)
        => bendCount > 0 ? snap.BendValues[bendOffset + bendCount - 1].Step : carry;

    private void JoinInto(FrameSnapshot snap, double time, double sustain, int stringIndex, ref NoteFlags sourceFlags, float endBend)
    {
        if ((sourceFlags & NoteFlags.LinkNext) == 0 || sustain <= 0) return;
        if (!_linkTargetIndex.TryGetValue(((long)Math.Round(time + sustain), stringIndex), out var t)) return;

        ref var targetFlags = ref t >= 0 ? ref snap.Notes[t].Flags : ref snap.ChordNotes[~t].Flags;
        if (t >= 0) snap.Notes[t].BendCarry = endBend;
        else snap.ChordNotes[~t].BendCarry = endBend;

        const NoteFlags wobble = NoteFlags.Vibrato | NoteFlags.Tremolo;
        if ((targetFlags & wobble & ~(sourceFlags & wobble)) != 0) targetFlags |= NoteFlags.RampIn;
        if ((sourceFlags & wobble & ~(targetFlags & wobble)) != 0) sourceFlags |= NoteFlags.RampOut;
    }
}
