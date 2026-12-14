namespace DotCharter.Services.Audio.Lyrics;

/// <summary>
///     Names the lines an auto-sync could not place, so the status line can say where to
///     listen instead of only how many syllables are doubtful.
/// </summary>
public static class LyricUnplacedLines
{
    /// <summary>
    ///     The 1-based numbers of the lines holding a syllable flagged
    ///     <see cref="LyricReviewReason.Unplaced" />, neighbours joined into ranges
    ///     ("8–12, 28–31"); empty when every line was placed.
    /// </summary>
    public static string Describe(IReadOnlyList<LyricPhrase> phrases)
    {
        ArgumentNullException.ThrowIfNull(phrases);
        var lines = Enumerable.Range(0, phrases.Count)
            .Where(i => phrases[i].Lyrics.Any(l => l.ReviewReasons.HasFlag(LyricReviewReason.Unplaced)))
            .Select(i => i + 1)
            .ToList();

        var ranges = new List<string>();
        for (var k = 0; k < lines.Count;)
        {
            var end = k;
            while (end + 1 < lines.Count && lines[end + 1] == lines[end] + 1) end++;
            ranges.Add(end == k ? $"{lines[k]}" : $"{lines[k]}–{lines[end]}");
            k = end + 1;
        }

        return string.Join(", ", ranges);
    }
}
