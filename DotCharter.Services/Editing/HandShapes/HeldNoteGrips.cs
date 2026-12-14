using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Tracks;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.HandShapes;

internal static class HeldNoteGrips
{
    internal static (int Changed, int Selected, int Conflicts) Apply(IChordNamingPolicy policy, TrackEditorContext track, IHistoryService history)
    {
        if (track.Level is not { } level) return default;

        var selection = track.Selection.SelectedHandShapes.ToHashSet();
        var shapes = level.HandShapes.Where(selection.Contains).OrderBy(h => h.Position).ToArray();
        if (shapes.Length == 0) return default;

        var pass = new FillPass(policy, track.Arrangement, level,
            ArrangementFingeringStyle.OfSong(track.Project, track.Arrangement));
        var targets = new List<HandShape>();
        var states = new List<HandShape>();
        HandShape? previous = null;
        foreach (var shape in shapes)
        {
            if (previous != null && BreaksRun(level, selection, previous, shape, pass))
                pass.Reset();
            previous = shape;

            if (pass.Fill(shape) is not { } state) continue;
            targets.Add(shape);
            states.Add(state);
        }

        var changed = targets.Count > 0 && pass.Commit(history, targets, states) ? targets.Count : 0;
        return (changed, shapes.Length, pass.Conflicts);
    }

    /// <summary>The status line for a result, saying why when nothing changed.</summary>
    internal static CommandResult Status((int Changed, int Selected, int Conflicts) result)
    {
        var (changed, selected, conflicts) = result;
        if (conflicts > 0)
        {
            return CommandResult.Done(conflicts == 1 ? "Status_HeldGripConflictOne" : "Status_HeldGripConflicts",
                changed, selected, conflicts);
        }

        return changed == 0 && selected > 0
            ? CommandResult.Counted(CommandOutcome.NothingToDo, "Status_HeldGripsUnchangedOne", "Status_HeldGripsUnchanged", selected)
            : CommandResult.Counted(changed == 0 ? CommandOutcome.NothingToDo : CommandOutcome.Done, "Status_HeldGripsChangedOne", "Status_HeldGripsChanged", changed);
    }

    // Two selected shapes in a row form one run unless they overlap, another hand shape sits
    // between them, or a sound starts in the gap. The gap's size does not matter: shapes often
    // end a grid step early because spacing and snapping trim them.
    private static bool BreaksRun(ChartLevel level, IReadOnlySet<HandShape> selection,
        HandShape previous, HandShape shape, FillPass pass)
    {
        if (shape.Position < previous.EndPosition) return true;
        if (shape.Position == previous.EndPosition) return false;
        return pass.SoundStartsIn(previous.EndPosition, shape.Position)
            || level.HandShapes.Any(h => !selection.Contains(h)
                && h.Position < shape.Position && h.EndPosition > previous.EndPosition);
    }

    private sealed class FillPass(IChordNamingPolicy policy, Arrangement arrangement, ChartLevel level, ArrangementFingeringStyle? songStyle)
    {
        private readonly IGrouping<FractionalPosition, Strike>[] _onsets = Strikes(level)
            .GroupBy(n => n.Position).OrderBy(g => g.Key).ToArray();
        private readonly HeldGripBatch _grips = new(policy, arrangement, songStyle, level.Anchors);
        private FretAnchor? _anchor;
        private int _start;

        public int Conflicts { get; private set; }

        public void Reset() => _grips.Held.Clear();

        public bool SoundStartsIn(FractionalPosition from, FractionalPosition to)
        {
            for (var i = _start; i < _onsets.Length && _onsets[i].Key < to; i++)
            {
                if (_onsets[i].Key >= from) return true;
            }

            return false;
        }

        public HandShape? Fill(HandShape shape)
        {
            var played = new Dictionary<int, int>();
            var conflict = false;
            while (_start < _onsets.Length && _onsets[_start].Key < shape.Position)
                _start++;

            var openingStrings = 0;
            for (var i = _start; i < _onsets.Length && shape.Covers(_onsets[i].Key); i++)
            {
                var onset = _onsets[i];
                if (openingStrings == 0) openingStrings = StruckStrings(onset);
                conflict |= ReadOnset(onset, played);
            }

            if (conflict)
            {
                Conflicts++;
                return null;
            }

            var state = shape.Clone();
            return _grips.Bind(state, played, openingStrings) ? state : null;
        }

        // Open strings never lift the fretting hand: a fretted note stays held until its string is
        // struck again, a fret-hand mute, or the hand moves out of its reach. An open string keeps
        // ringing in later grips until its string is struck again or a mute stops it.
        private bool ReadOnset(IGrouping<FractionalPosition, Strike> onset, Dictionary<int, int> played)
        {
            if (onset.Any(n => n.IsMuteMarker) || onset.All(n => n.Fret < 0)) Reset();
            ReleaseOutOfReach(onset);

            var conflict = false;
            foreach (var note in onset)
            {
                if (note.Fret < 0) continue;
                if (played.TryGetValue(note.StringIndex, out var fret) && fret != note.Fret) conflict = true;
                played[note.StringIndex] = note.Fret;
                _grips.Held[note.StringIndex] = note.Fret;
            }

            return conflict;
        }

        // A held fret drops when the FHP moves and leaves it outside the new hand position, or when
        // a newly fretted note lies more than HandModel.HeldNoteStretch frets away from it.
        private void ReleaseOutOfReach(IGrouping<FractionalPosition, Strike> onset)
        {
            var anchor = FretAnchorLookup.InEffectAt(level.Anchors, onset.Key);
            if (!ReferenceEquals(anchor, _anchor))
            {
                _anchor = anchor;
                if (anchor != null)
                    Release(fret => fret < anchor.Fret || fret > anchor.Fret + anchor.Width - 1);
            }

            foreach (var note in onset)
            {
                if (note.Fret > arrangement.Capo)
                    Release(fret => Math.Abs(fret - note.Fret) > HandModel.HeldNoteStretch);
            }
        }

        private void Release(Func<int, bool> outOfReach)
        {
            foreach (var (guitarString, fret) in _grips.Held.ToArray())
            {
                if (fret > arrangement.Capo && outOfReach(fret)) _grips.Held.Remove(guitarString);
            }
        }

        public bool Commit(IHistoryService history, List<HandShape> targets, List<HandShape> states)
        {
            var rebind = new MutateHandShapesAction(level.HandShapes, targets, targets.Select(h => h.Clone()), states);
            return _grips.Commit(history, rebind, "History_GripsFromHeldNotes");
        }
    }

    internal static IEnumerable<Strike> Strikes(ChartLevel level)
    {
        foreach (var note in level.Notes)
            yield return new Strike(note.Position, note.StringIndex, PlayedFret(note.Fret, note.Mute), note.Sustain, note);

        foreach (var chord in level.Chords)
        {
            foreach (var note in chord.ChordNotes)
                yield return new Strike(chord.Position, note.StringIndex, PlayedFret(note.Fret, note.Mute), note.Sustain, chord);
        }

        foreach (var mute in level.FretHandMutes)
            yield return new Strike(mute.Position, -1, -1, FractionalPosition.Zero, null, IsMuteMarker: true);
    }

    private static int PlayedFret(int fret, MuteType mute) => mute == MuteType.Full ? -1 : fret;

    internal static int StruckStrings(IEnumerable<Strike> onset)
    {
        var mask = 0;
        foreach (var strike in onset)
        {
            if (strike.Fret >= 0) mask |= ChordTemplate.GhostBit(strike.StringIndex);
        }

        return mask;
    }

    internal readonly record struct Strike(FractionalPosition Position, int StringIndex, int Fret,
        FractionalPosition Sustain, ITimedElement? Source, bool IsMuteMarker = false)
    {
        public bool CanRing => Fret >= 0 && Sustain > FractionalPosition.Zero;
        public FractionalPosition End => Position + Sustain;

        public bool IsSelected(IReadOnlySet<ITimedElement> selection) => Source != null && selection.Contains(Source);
    }
}
