using System.Globalization;
using System.Text.RegularExpressions;
using DotCharter.Core.Domain.Guitar;
using DotCharter.Core.Domain.Primitives;
using DotCharter.Core.Timing;

namespace DotCharter.Core.Linking;

/// <summary>
///     One note where a near repeat differs from its riff: the beat inside the bar (0-based, on the matcher's grid),
///     the sound the riff plays there and the one this bar plays (either null when only one side has a sound).
/// </summary>
public sealed record NearRepeatNote(Fraction Beat, ITimedElement? Reference, ITimedElement? Other,
    NearRepeatDetail Detail = NearRepeatDetail.None);

/// <summary>What two sounds that print as the same string/fret still differ in (the biggest one, in this order).</summary>
public enum NearRepeatDetail
{
    /// <summary>Nothing to add: the two sides already read differently, or one side is empty.</summary>
    None,

    /// <summary>One side is a chord, the other a single note.</summary>
    SoundKind,

    /// <summary>The chord template (its frets, ghost notes or arpeggio marks) differs.</summary>
    ChordShape,

    /// <summary>A technique differs: mute, hammer-on, slide, accent, vibrato and so on.</summary>
    Technique,

    /// <summary>The bend points differ.</summary>
    Bend,

    /// <summary>They differ in something none of the above names.</summary>
    Other
}

/// <summary>One bar that nearly repeats a riff, with every note where it differs from the riff's first copy.</summary>
public sealed record NearRepeatBar(int Measure, IReadOnlyList<NearRepeatNote> Differences);

/// <summary>
///     A riff and the bars that play it except for one or two notes. <see cref="ReferenceMeasures" /> are the bars
///     that play the riff exactly (at least two, and more than any one variant); <see cref="Variants" /> the odd ones
///     out. Measures index <see cref="MeasureContentIndex.Measures" />.
/// </summary>
public sealed record NearRepeatGroup(IReadOnlyList<int> ReferenceMeasures, IReadOnlyList<NearRepeatBar> Variants);

/// <summary>
///     Finds bars that nearly repeat a riff. Bars are compared by the link comparison's own sound tokens
///     (<see cref="MeasureContentIndex.SoundTokensFor" /> under <see cref="MeasureContentOptions.SoundsOnly" />: onset,
///     string, fret, techniques, chord shape), with two allowances a link does not make: onsets are rounded to
///     1/<see cref="GridPerBeat" /> of a beat, so tiny timing jitter does not count, and sustains are not compared.
///     Two bars of the same time signature are near repeats when each has at most <see cref="MaxDifferences" />
///     notes the other lacks and they share at least twice as many as they differ in. Exact repeats are never
///     reported. Bars are matched through an inverted index over their tokens, so the cost grows with the number of
///     bars that share a token, never with every pair of bars.
/// </summary>
public static class NearRepeatFinder
{
    /// <summary>Onsets are compared on a grid of this many steps per beat.</summary>
    public const int GridPerBeat = 48;

    /// <summary>The most notes a bar may differ in and still nearly repeat another.</summary>
    public const int MaxDifferences = 2;

    /// <summary>A bar with fewer sounds than this is too thin to call a riff.</summary>
    public const int MinSounds = 3;

    private static readonly Regex SustainPattern = new(@"~(~|L?\d+(?:\+\d+/\d+)?)", RegexOptions.CultureInvariant);

    /// <summary>Every near-repeat group in the level <paramref name="index" /> reads, in bar order.</summary>
    public static IReadOnlyList<NearRepeatGroup> Find(MeasureContentIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        var shapes = Shapes(index);
        var near = NearPairs(shapes);
        var byReference = new SortedDictionary<int, List<NearRepeatBar>>();
        for (var v = 0; v < shapes.Count; v++)
        {
            var variant = shapes[v];
            var reference = near[v].Where(r => shapes[r].Measures.Count >= 2 && shapes[r].Measures.Count > variant.Measures.Count)
                .OrderByDescending(r => shapes[r].Measures.Count).ThenBy(r => shapes[r].Measures[0]).Cast<int?>().FirstOrDefault();
            if (reference is not { } r1) continue;
            if (!byReference.TryGetValue(r1, out var bars)) byReference[r1] = bars = [];
            bars.AddRange(variant.Measures.Select(m => new NearRepeatBar(m, Differences(index, shapes[r1].Measures[0], m))));
        }

        return [.. byReference.Select(g => new NearRepeatGroup(shapes[g.Key].Measures, [.. g.Value.OrderBy(b => b.Measure)]))
            .OrderBy(g => Math.Min(g.ReferenceMeasures[0], g.Variants[0].Measure))];
    }

    /// <summary>
    ///     The bars that nearly repeat <paramref name="source" /> (never the bars that play it exactly), whichever of
    ///     the two holds the riff: the targets of "copy to near repeats".
    /// </summary>
    public static IReadOnlyList<int> NearRepeatsOf(MeasureContentIndex index, int source)
    {
        ArgumentNullException.ThrowIfNull(index);
        var shapes = Shapes(index);
        var own = shapes.FindIndex(s => s.Measures.Contains(source));
        if (own < 0) return [];
        var near = NearPairs(shapes);
        return [.. near[own].SelectMany(s => shapes[s].Measures).Order()];
    }

    /// <summary>The differing notes of bar <paramref name="other" /> against bar <paramref name="reference" />, by beat.</summary>
    public static IReadOnlyList<NearRepeatNote> Differences(MeasureContentIndex index, int reference, int other)
    {
        ArgumentNullException.ThrowIfNull(index);
        var a = Bar(index, reference);
        var b = Bar(index, other);
        var onlyA = Minus(a, b);
        var onlyB = Minus(b, a);
        return [.. onlyA.Select(t => t.Step).Concat(onlyB.Select(t => t.Step)).Distinct().Order().SelectMany(step =>
        {
            var left = onlyA.Where(t => t.Step == step).ToList();
            var right = onlyB.Where(t => t.Step == step).ToList();
            return Enumerable.Range(0, Math.Max(left.Count, right.Count)).Select(i => new NearRepeatNote(new Fraction(step, GridPerBeat),
                i < left.Count ? left[i].Sound : null, i < right.Count ? right[i].Sound : null,
                i < left.Count && i < right.Count ? Explain(left[i], right[i]) : NearRepeatDetail.None));
        })];
    }

    /// <summary>A sound as string/fret (strings counted from 1), a chord as its notes joined by "+"; "-" for none.</summary>
    public static string Describe(ITimedElement? sound) => sound switch
    {
        GuitarNote note => string.Create(CultureInfo.InvariantCulture, $"{note.StringIndex + 1}/{note.Fret}"),
        Chord chord => string.Join("+", chord.ChordNotes.Select(n => string.Create(CultureInfo.InvariantCulture, $"{n.StringIndex + 1}/{n.Fret}"))),
        _ => "-"
    };

    /// <summary>
    ///     What two sounds that read the same as string/fret differ in, from the link comparison's own token text:
    ///     None when the printed string/fret already differs (the message shows that).
    /// </summary>
    private static NearRepeatDetail Explain(Token reference, Token other)
    {
        if (Describe(reference.Sound) != Describe(other.Sound)) return NearRepeatDetail.None;
        if (reference.Kind != other.Kind) return NearRepeatDetail.SoundKind;
        if (Header(reference.Body) != Header(other.Body)) return NearRepeatDetail.ChordShape;
        if (!Pieces(reference.Body, bend: false).SequenceEqual(Pieces(other.Body, bend: false), StringComparer.Ordinal))
            return NearRepeatDetail.Technique;
        return Pieces(reference.Body, bend: true).SequenceEqual(Pieces(other.Body, bend: true), StringComparer.Ordinal)
            ? NearRepeatDetail.Other
            : NearRepeatDetail.Bend;
    }

    /// <summary>A token body up to its first technique, bend or chord note list: the string/fret or the chord template.</summary>
    private static string Header(string body)
    {
        var end = body.AsSpan().IndexOfAny(',', '[');
        return end < 0 ? body : body[..end];
    }

    /// <summary>The sorted technique pieces (or bend pieces) of a token body; positions and frets are not pieces.</summary>
    private static List<string> Pieces(string body, bool bend)
    {
        var pieces = body.Split([',', ';', '[', ']'], StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .Where(p => !char.IsDigit(p[0]) && (p[0] == 'b' && p.Contains('=', StringComparison.Ordinal)) == bend)
            .ToList();
        pieces.Sort(StringComparer.Ordinal);
        return pieces;
    }

    /// <summary>The bar's sounds as (grid step, comparison text, sound), duplicates kept apart by an occurrence count.</summary>
    private static List<Token> Bar(MeasureContentIndex index, int measure)
    {
        var tokens = new List<Token>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (sound, raw) in index.SoundTokensFor(measure))
        {
            var colon = raw.IndexOf(':', StringComparison.Ordinal);
            var onset = colon < 0 ? raw[1..] : raw[1..colon];
            var step = MeasureContentDifference.TryBeats(onset, out var beats)
                ? (int)Math.Round((double)beats.Numerator * GridPerBeat / beats.Denominator, MidpointRounding.AwayFromZero)
                : 0;
            var body = SustainPattern.Replace(colon < 0 ? "" : raw[colon..], "");
            var text = string.Create(CultureInfo.InvariantCulture, $"{raw[0]}{step}{body}");
            seen[text] = seen.TryGetValue(text, out var n) ? n + 1 : 1;
            tokens.Add(new Token(step, string.Create(CultureInfo.InvariantCulture, $"{text}#{seen[text]}"), sound, raw[0], body));
        }

        return tokens;
    }

    private static List<Token> Minus(List<Token> a, List<Token> b)
    {
        var other = b.Select(t => t.Text).ToHashSet(StringComparer.Ordinal);
        return [.. a.Where(t => !other.Contains(t.Text))];
    }

    /// <summary>The level's bars grouped by what they play (exact repeats share one shape), thin bars left out.</summary>
    private static List<Shape> Shapes(MeasureContentIndex index)
    {
        var byKey = new Dictionary<string, Shape>(StringComparer.Ordinal);
        var shapes = new List<Shape>();
        for (var m = 0; m < index.Measures.Count; m++)
        {
            var tokens = Bar(index, m);
            if (tokens.Count < MinSounds) continue;
            var measure = index.Measures[m];
            var layout = string.Create(CultureInfo.InvariantCulture, $"{measure.BeatsInMeasure}/{measure.NoteDenominator}x{measure.BeatCount}");
            var texts = tokens.Select(t => t.Text).Order(StringComparer.Ordinal).ToArray();
            var key = layout + "|" + string.Join("|", texts);
            if (!byKey.TryGetValue(key, out var shape))
            {
                byKey[key] = shape = new Shape(layout, texts, []);
                shapes.Add(shape);
            }

            shape.Measures.Add(m);
        }

        return shapes;
    }

    /// <summary>For each shape, the other shapes it nearly repeats, found through an inverted index over the tokens.</summary>
    private static List<int>[] NearPairs(List<Shape> shapes)
    {
        var postings = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var s = 0; s < shapes.Count; s++)
        {
            foreach (var text in shapes[s].Tokens)
            {
                if (!postings.TryGetValue(text, out var list)) postings[text] = list = [];
                list.Add(s);
            }
        }

        var near = new List<int>[shapes.Count];
        var shared = new int[shapes.Count];
        var touched = new List<int>();
        for (var a = 0; a < shapes.Count; a++)
        {
            near[a] = [];
            foreach (var b in touched) shared[b] = 0;
            touched.Clear();
            foreach (var text in shapes[a].Tokens)
            {
                foreach (var b in postings[text])
                {
                    if (shared[b]++ == 0) touched.Add(b);
                }
            }

            touched.Sort();
            foreach (var b in touched)
            {
                if (b == a || shapes[b].Layout != shapes[a].Layout) continue;
                var onlyA = shapes[a].Tokens.Length - shared[b];
                var onlyB = shapes[b].Tokens.Length - shared[b];
                var differ = Math.Max(onlyA, onlyB);
                if (differ <= MaxDifferences && shared[b] >= 2 * differ) near[a].Add(b);
            }
        }

        return near;
    }

    private sealed record Token(int Step, string Text, ITimedElement Sound, char Kind, string Body);

    private sealed record Shape(string Layout, string[] Tokens, List<int> Measures);
}
