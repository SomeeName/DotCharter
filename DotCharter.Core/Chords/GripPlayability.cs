using DotCharter.Core.Domain.Guitar;
using DotCharter.Core.Fretboard;

namespace DotCharter.Core.Chords;

/// <summary>What makes a grip unplayable.</summary>
public enum GripFaultKind
{
    /// <summary>A finger lies flat across a fret while another string under it is fretted lower.</summary>
    BarreOverLowerFret,

    /// <summary>Two fingers on neighbouring strings in crossed order: the higher finger on the lower fret.</summary>
    CrossedFingers,

    /// <summary>One finger is asked to press two different frets at once.</summary>
    FingerOnTwoFrets,

    /// <summary>The fretted strings spread over more frets than a hand can hold.</summary>
    StretchTooWide
}

/// <summary>
///     One reason a grip cannot be played. <see cref="Finger" /> and <see cref="Fret" /> are the finger and fret the
///     fault is about (the barring finger, the lower-numbered crossed finger, the finger on two frets, or the lowest
///     fretted fret for a stretch); <see cref="OtherFinger" /> and <see cref="OtherFret" /> are the other side (the
///     string fretted lower under the barre, the higher-numbered crossed finger, the finger's second fret, or the
///     highest fretted fret). A finger is -1 where none applies.
/// </summary>
public readonly record struct GripFault(GripFaultKind Kind, int Finger, int Fret, int OtherFinger, int OtherFret);

/// <summary>
///     Finds grips no hand can play: a barre over a string another finger frets lower, fingers in crossed
///     order on neighbouring strings, one finger on two frets, and a held grip wider than a hand can stretch
///     (<see cref="TooWide" />). Ghost strings count, because a hand shape holds them
///     too. Open strings (at or below the capo) and the thumb are not fretting fingers here.
///     <para>
///         Shared by the chart check (<c>GripPlayabilityRule</c>) and the fingering generator
///         (<see cref="ChordTemplateFingerSetter" />), so the generator never writes a grip the check would report.
///     </para>
///     <para>
///         A crossed pair whose lower finger is the grip's LOWEST finger is left out: that is already I44
///         ("possibly wrong chord fingering": a string fretted below the lowest finger), and one mistake gets one
///         finding.
///     </para>
/// </summary>
public static class GripPlayability
{
    /// <summary>
    ///     The widest physical reach, the distance from fret wire 1 to fret wire 6: a grip from fret 1 to fret 6
    ///     at the nut, about the "five frets" a hand can hold with a stretch. Measured on the owner's finished
    ///     charts (190 arrangements), the widest held grip reaches about 70 % of this.
    /// </summary>
    private static readonly double WidestReach = Reach(1, 6);


    /// <summary>Every fault of <paramref name="template" />, or an empty list for a playable grip.</summary>
    public static IReadOnlyList<GripFault> Faults(ChordTemplate? template, int capo = 0)
    {
        if (template == null || template.Frets.Count == 0) return [];
        var fretted = Fretted(template, capo);
        if (fretted.Count == 0) return [];

        var faults = new List<GripFault>();
        var twoFrets = AddFingerOnTwoFrets(fretted, faults);
        AddBarreOverLowerFret(fretted, twoFrets, faults);
        AddCrossedFingers(fretted, twoFrets, faults);
        AddStretch(fretted, faults);
        return faults;
    }

    /// <summary>
    ///     True when <paramref name="template" />'s FINGERS are at fault: a finger on two frets, a barre over a lower
    ///     fret or crossed fingers (every <see cref="Faults" /> kind but <see cref="GripFaultKind.StretchTooWide" />,
    ///     which no fingering mends). The same checks as <see cref="Faults" />, on the stack: the fingering
    ///     suggester asks this for every grip it fingers, on the hand-shape suggester's hot path.
    /// </summary>
    public static bool HasFingerFault(ChordTemplate template, int capo = 0)
    {
        var count = template.Frets.Count;
        if (count == 0) return false;
        var fretted = count <= 16 ? stackalloc Pressed[count] : new Pressed[count];
        var n = 0;
        foreach (var (s, fret) in template.Frets)
        {
            if (fret <= 0 || fret <= capo) continue;
            var finger = template.Fingers.TryGetValue(s, out var f) && f >= 1 ? f : -1;
            // Insertion sort by string, low string first, as Fretted sorts.
            var i = n++;
            for (; i > 0 && fretted[i - 1].String > s; i--) fretted[i] = fretted[i - 1];
            fretted[i] = new Pressed(s, fret, finger);
        }

        fretted = fretted[..n];
        var twoFrets = FingersOnTwoFrets(fretted);
        return twoFrets != 0 || HasBarreOverLowerFret(fretted) || HasCrossedFingers(fretted);
    }

    // A bit per finger (1 << finger) that presses two different frets.
    private static int FingersOnTwoFrets(ReadOnlySpan<Pressed> fretted)
    {
        var bad = 0;
        for (var i = 0; i < fretted.Length; i++)
        {
            for (var j = i + 1; j < fretted.Length; j++)
            {
                var (a, b) = (fretted[i], fretted[j]);
                if (a.Finger is >= 1 and < 31 && a.Finger == b.Finger && a.Fret != b.Fret) bad |= 1 << a.Finger;
            }
        }

        return bad;
    }

    // Called only when no finger is on two frets, so every string a finger holds sits on one fret.
    private static bool HasBarreOverLowerFret(ReadOnlySpan<Pressed> fretted)
    {
        for (var i = 0; i < fretted.Length; i++)
        {
            var barre = fretted[i];
            if (barre.Finger < 1) continue;
            var high = -1;
            for (var j = i + 1; j < fretted.Length; j++)
            {
                if (fretted[j].Finger == barre.Finger) high = fretted[j].String;
            }

            for (var j = i + 1; j < fretted.Length && fretted[j].String < high; j++)
            {
                if (fretted[j].Fret < barre.Fret) return true;
            }
        }

        return false;
    }

    // Called only when no finger is on two frets.
    private static bool HasCrossedFingers(ReadOnlySpan<Pressed> fretted)
    {
        var lowest = int.MaxValue;
        foreach (var p in fretted)
        {
            if (p.Finger >= 1) lowest = Math.Min(lowest, p.Finger);
        }

        var previous = -1;
        for (var i = 0; i < fretted.Length; i++)
        {
            if (fretted[i].Finger < 1) continue;
            if (previous >= 0)
            {
                var (a, b) = (fretted[previous], fretted[i]);
                var (lo, hi) = a.Finger < b.Finger ? (a, b) : (b, a);
                if (b.String - a.String == 1 && lo.Finger != hi.Finger && lo.Finger != lowest && lo.Fret > hi.Fret) return true;
            }

            previous = i;
        }

        return false;
    }

    /// <summary>True when <paramref name="template" /> has no fault.</summary>
    public static bool IsPlayable(ChordTemplate? template, int capo = 0) => Faults(template, capo).Count == 0;

    private readonly record struct Pressed(int String, int Fret, int Finger);

    /// <summary>The strings fretted above the capo, low string first, with their finger (-1 when none or the thumb).</summary>
    private static List<Pressed> Fretted(ChordTemplate template, int capo)
    {
        var list = new List<Pressed>(template.Frets.Count);
        foreach (var (s, fret) in template.Frets)
        {
            if (fret <= 0 || fret <= capo) continue;
            var finger = template.Fingers.TryGetValue(s, out var f) && f >= 1 ? f : -1;
            list.Add(new Pressed(s, fret, finger));
        }

        list.Sort((a, b) => a.String.CompareTo(b.String));
        return list;
    }

    /// <summary>Adds one fault per finger that presses two frets; returns those fingers.</summary>
    private static HashSet<int> AddFingerOnTwoFrets(List<Pressed> fretted, List<GripFault> faults)
    {
        var bad = new HashSet<int>();
        foreach (var group in fretted.Where(p => p.Finger >= 1).GroupBy(p => p.Finger))
        {
            var low = group.Min(p => p.Fret);
            var high = group.Max(p => p.Fret);
            if (low == high) continue;
            bad.Add(group.Key);
            faults.Add(new GripFault(GripFaultKind.FingerOnTwoFrets, group.Key, low, group.Key, high));
        }

        return bad;
    }

    /// <summary>
    ///     A finger on two or more strings at one fret lies flat across every string between its ends; a string
    ///     there fretted LOWER cannot sound its fret, the barre stops it first.
    /// </summary>
    private static void AddBarreOverLowerFret(List<Pressed> fretted, HashSet<int> twoFrets, List<GripFault> faults)
    {
        foreach (var group in fretted.Where(p => p.Finger >= 1 && !twoFrets.Contains(p.Finger)).GroupBy(p => p.Finger))
        {
            if (group.Count() < 2) continue;
            var barreFret = group.First().Fret;
            var low = group.Min(p => p.String);
            var high = group.Max(p => p.String);
            foreach (var p in fretted)
            {
                if (p.String <= low || p.String >= high || p.Fret >= barreFret) continue;
                faults.Add(new GripFault(GripFaultKind.BarreOverLowerFret, group.Key, barreFret, p.Finger, p.Fret));
            }
        }
    }

    /// <summary>
    ///     Neighbouring strings whose fingers cross: the lower-numbered finger on the higher fret. The grip's lowest
    ///     finger is skipped (I44 reports that).
    /// </summary>
    private static void AddCrossedFingers(List<Pressed> fretted, HashSet<int> twoFrets, List<GripFault> faults)
    {
        var fingered = fretted.Where(p => p.Finger >= 1 && !twoFrets.Contains(p.Finger)).ToList();
        if (fingered.Count < 2) return;
        var lowest = fingered.Min(p => p.Finger);
        for (var i = 0; i + 1 < fingered.Count; i++)
        {
            var (a, b) = (fingered[i], fingered[i + 1]);
            if (b.String - a.String != 1) continue;
            var (lo, hi) = a.Finger < b.Finger ? (a, b) : (b, a);
            if (lo.Finger == hi.Finger || lo.Finger == lowest || lo.Fret <= hi.Fret) continue;
            faults.Add(new GripFault(GripFaultKind.CrossedFingers, lo.Finger, lo.Fret, hi.Finger, hi.Fret));
        }
    }

    /// <summary>
    ///     True when one hand cannot hold frets <paramref name="low" /> and <paramref name="high" /> at once: more
    ///     than <see cref="HandModel.WidestGrip" /> frets apart, or physically wider than frets 1 to 6 at the nut.
    /// </summary>
    public static bool TooWide(int low, int high) => high - low > HandModel.WidestGrip || Reach(low, high) > WidestReach + 1e-9;

    /// <summary>The distance between two fret wires, as a fraction of the scale length.</summary>
    private static double Reach(int low, int high) => Math.Pow(2, -low / 12.0) - Math.Pow(2, -high / 12.0);

    private static void AddStretch(List<Pressed> fretted, List<GripFault> faults)
    {
        var low = fretted.Min(p => p.Fret);
        var high = fretted.Max(p => p.Fret);
        if (TooWide(low, high)) faults.Add(new GripFault(GripFaultKind.StretchTooWide, -1, low, -1, high));
    }
}
