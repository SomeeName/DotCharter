namespace DotCharter.Analysis.Lyrics;

/// <summary>
///     Which sheet lines the forced path may leave out (<see cref="CtcLineSkip" />), and at what
///     cost: every line at <see cref="CostPerToken" /> for each token it holds, or exactly the
///     lines in <see cref="Forced" /> (named by the index of the star before them) for free.
/// </summary>
internal sealed record LyricLineSkipPlan(double? CostPerToken, IReadOnlySet<int>? Forced)
{
    /// <summary>The jumps for one aligned part whose first token is <paramref name="offset" /> in the whole sheet.</summary>
    internal List<CtcLineSkip> For(IReadOnlyList<int> tokens, int offset, int starId)
    {
        var skips = new List<CtcLineSkip>();
        var previousStar = -1;
        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i] != starId) continue;
            if (previousStar >= 0 && i > previousStar + 1)
            {
                if (Forced?.Contains(previousStar + offset) == true)
                    skips.Add(new CtcLineSkip(previousStar, i, 0.0));
                else if (CostPerToken is { } cost)
                    skips.Add(new CtcLineSkip(previousStar, i, cost * (i - previousStar - 1)));
            }

            previousStar = i;
        }

        return skips;
    }

    /// <summary>The lines a path left out, by the index of the star before each.</summary>
    internal static HashSet<int> SkippedLines(CtcAlignment path, IReadOnlyList<int> tokens, int starId)
    {
        var lines = new HashSet<int>();
        for (var i = 0; i + 1 < tokens.Count; i++)
            if (tokens[i] == starId && tokens[i + 1] != starId && path.Tokens[i + 1].IsSkipped) lines.Add(i);

        return lines;
    }
}
