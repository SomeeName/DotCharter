namespace DotCharter.Services.Editing.Arrangements;

/// <summary>
///     One pitch to place: what it sounds, the open pitch of the string it came from, and the new string with that same
///     open pitch (-1 when none, or when the note moved by an octave) — the string it keeps when it can.
/// </summary>
internal readonly record struct PlacementPart(int Pitch, int OldOpen, int KeepString);

/// <summary>
///     The first placement of a note or a chord on the new neck of a tuning conversion: one string per pitch, every
///     string at most once. It keeps a string that sounds the same, keeps a chord's span inside a hand, keeps low
///     pitches on low strings and stays near the hand's last fret; the refret engine then smooths each run of moved
///     notes (<see cref="TuningConversionService" />). A pitch with no string left is null (left out and reported).
/// </summary>
internal static class TuningPlacement
{
    private const int MaxSpan = 4;
    private const double DropCost = 1000;

    public static (int String, int Fret)?[] Place(TuningNeck neck, IReadOnlyList<PlacementPart> parts, int handFret,
        int preferredString = -1)
    {
        var search = new Search(neck, parts, handFret, preferredString);
        search.Run(0, 0);
        return search.Best;
    }

    private sealed class Search(TuningNeck neck, IReadOnlyList<PlacementPart> parts, int handFret, int preferredString)
    {
        private readonly (int String, int Fret)?[] _current = new (int, int)?[parts.Count];
        private readonly bool[] _used = new bool[neck.StringCount];
        private double _bestCost = double.MaxValue;

        public (int String, int Fret)?[] Best { get; } = new (int, int)?[parts.Count];

        public void Run(int index, double drops)
        {
            if (drops >= _bestCost) return;
            if (index == parts.Count)
            {
                var cost = drops + Cost();
                if (cost >= _bestCost) return;
                _bestCost = cost;
                Array.Copy(_current, Best, _current.Length);
                return;
            }

            for (var s = 0; s < neck.StringCount; s++)
            {
                if (_used[s] || neck.FretFor(s, parts[index].Pitch) is not { } fret) continue;
                _used[s] = true;
                _current[index] = (s, fret);
                Run(index + 1, drops);
                _used[s] = false;
            }

            _current[index] = null;
            Run(index + 1, drops + DropCost);
        }

        private double Cost()
        {
            var cost = 0.0;
            int? low = null, high = null;
            for (var i = 0; i < parts.Count; i++)
            {
                if (_current[i] is not var (s, fret)) continue;
                var part = parts[i];
                if (part.KeepString >= 0 && s != part.KeepString) cost += 5;
                if (parts.Count == 1 && preferredString >= 0 && s != preferredString) cost += 3;
                cost += 0.01 * Math.Abs((neck.OpenPitch(s) ?? 0) - part.OldOpen) + 0.01 * fret;
                cost += Inversions(i, s);
                if (fret <= 0) continue;
                low = Math.Min(low ?? fret, fret);
                high = Math.Max(high ?? fret, fret);
            }

            if (low is not { } lo || high is not { } hi) return cost;
            var span = hi - lo;
            cost += 0.5 * span + (span > MaxSpan ? 50 * (span - MaxSpan) : 0);
            return handFret > 0 ? cost + 0.3 * Math.Abs(lo - handFret) : cost;
        }

        // A lower pitch on a higher string than a later part: a crossed voicing.
        private double Inversions(int index, int stringIndex)
        {
            var cost = 0.0;
            for (var j = index + 1; j < parts.Count; j++)
            {
                if (_current[j] is not var (other, _)) continue;
                var pitchOrder = parts[index].Pitch.CompareTo(parts[j].Pitch);
                if (pitchOrder != 0 && pitchOrder != stringIndex.CompareTo(other)) cost += 2;
            }

            return cost;
        }
    }
}
