namespace DotCharter.Services.Editing.Maintenance;

/// <summary>What one Add silence step switches between: both audio names, the stems each side recorded,
///     and the silence it added.</summary>
internal sealed record SpliceSides(
    string OriginalAudio,
    string PaddedAudio,
    IReadOnlyList<(string Name, string Path)> OriginalStems,
    IReadOnlyList<(string Name, string Path)> PaddedStems,
    double LeadingSeconds,
    double TrailingSeconds);

/// <summary>Small helpers for the stem lists an Add silence step compares and swaps.</summary>
internal static class SpliceStemSet
{
    public static IReadOnlyList<(string Name, string Path)> Of(IEnumerable<Stem> stems) =>
        [.. stems.Select(s => (s.Name, s.Path))];

    public static List<Stem> Clone(IEnumerable<Stem> stems) =>
    [
        .. stems.Select(s => new Stem
        {
            Local = s.Local, Name = s.Name, Offset = s.Offset, Path = s.Path, Volume = s.Volume, Muted = s.Muted,
            Solo = s.Solo
        })
    ];

    /// <summary>Same names and files in the same order: the stems a side recorded, untouched since.</summary>
    public static bool Same(IReadOnlyList<Stem> stems, IReadOnlyList<(string Name, string Path)> recorded) =>
        stems.Count == recorded.Count && stems.Select((s, i) =>
            string.Equals(s.Name, recorded[i].Name, StringComparison.Ordinal) &&
            string.Equals(s.Path, recorded[i].Path, StringComparison.OrdinalIgnoreCase)).All(same => same);

    public static void Replace(ICollection<Stem> target, IEnumerable<Stem> stems)
    {
        var copy = Clone(stems);
        target.Clear();
        foreach (var stem in copy) target.Add(stem);
    }
}

/// <summary>
///     The stem sets one step has already lined up, both ways round, so undoing and redoing again swaps
///     back to files that exist instead of writing new ones.
/// </summary>
internal sealed class SpliceStemMemo
{
    private readonly Dictionary<string, List<Stem>> _known = new(StringComparer.OrdinalIgnoreCase);

    public void Remember(bool toPadded, IReadOnlyList<Stem> from, IReadOnlyList<Stem> to)
    {
        _known[Key(toPadded, from)] = SpliceStemSet.Clone(to);
        _known[Key(!toPadded, to)] = SpliceStemSet.Clone(from);
    }

    public List<Stem>? TryGet(bool toPadded, IReadOnlyList<Stem> from, Func<Stem, bool> exists) =>
        _known.TryGetValue(Key(toPadded, from), out var known) && known.All(exists) ? SpliceStemSet.Clone(known) : null;

    private static string Key(bool toPadded, IEnumerable<Stem> stems) =>
        (toPadded ? "padded|" : "original|") + string.Join("|", stems.Select(s => s.Name + "=" + s.Path));
}
