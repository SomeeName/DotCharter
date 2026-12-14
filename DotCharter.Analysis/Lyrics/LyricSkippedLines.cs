namespace DotCharter.Analysis.Lyrics;

/// <summary>
///     Places the sheet lines the forced path left out (<see cref="CtcLineSkip" />): a line sung
///     somewhere else, a backing line written after the line it is sung inside, or a line not sung
///     at all. Its neighbours then stay where they are sung, and the line itself gets a best guess
///     in the frames between them: where the path with every line put it, when that still lies
///     between them, or else aligned there on its own. The caller flags it for the charter to check.
/// </summary>
internal static class LyricSkippedLines
{
    /// <summary>
    ///     Gives every skipped token a span again, aligning each run of skipped lines over the frames
    ///     between the placed tokens around it. A run that does not fit there stays skipped, and
    ///     its syllables are interpolated. <c>skipped</c> comes back true for every token the
    ///     path left out.
    /// </summary>
    internal static CtcAlignment Place(
        CtcAlignment alignment, CtcAlignment? everyLine, CtcEmissions emissions, IReadOnlyList<int> tokens, LyricVocabulary vocabulary,
        double starLogProb, int endFrame, out bool[] skipped, CancellationToken ct)
    {
        skipped = alignment.Tokens.Select(t => t.IsSkipped).ToArray();
        if (!skipped.Contains(true)) return alignment;

        var spans = alignment.Tokens.ToArray();
        var i = 0;
        while (i < spans.Length)
        {
            ct.ThrowIfCancellationRequested();
            if (!skipped[i])
            {
                i++;
                continue;
            }

            // A run of skipped lines: the lines and the stars between them, up to the next placed
            // token that is not a star.
            var first = i;
            var last = i;
            while (last + 1 < spans.Length && (skipped[last + 1] || tokens[last + 1] == vocabulary.StarId)) last++;
            while (last > first && !skipped[last]) last--;

            var fromFrame = PlacedEnd(spans, skipped, tokens, vocabulary.StarId, first) + 1;
            var toFrame = PlacedStart(spans, skipped, tokens, vocabulary.StarId, last, endFrame);
            var run = new List<int> { vocabulary.StarId };
            run.AddRange(tokens.Skip(first).Take(last - first + 1));
            run.Add(vocabulary.StarId);
            var frames = toFrame - fromFrame;
            if (everyLine is { Succeeded: true } kept && Fits(kept, first, last, fromFrame, toFrame))
            {
                for (var k = first; k <= last; k++) spans[k] = kept.Tokens[k];
            }
            else if (frames > 0)
            {
                var part = CtcForcedAligner.Align(
                    emissions.LogProbs.AsSpan(fromFrame * emissions.Width, frames * emissions.Width), frames, emissions.Width,
                    run, vocabulary.BlankId, vocabulary.StarId, starLogProb, ct);
                if (part.Succeeded)
                {
                    for (var k = first; k <= last; k++)
                    {
                        var s = part.Tokens[k - first + 1];
                        spans[k] = new TokenSpan(s.StartFrame + fromFrame, s.EndFrame + fromFrame, s.Score);
                    }
                }
            }

            i = last + 1;
        }

        return alignment with { Tokens = spans };
    }

    /// <summary>Whether every token of the run has a span inside the frames between its placed neighbours.</summary>
    private static bool Fits(CtcAlignment path, int first, int last, int fromFrame, int toFrame)
    {
        for (var k = first; k <= last; k++)
        {
            var span = path.Tokens[k];
            if (span.IsSkipped || span.StartFrame < fromFrame || span.EndFrame >= toFrame) return false;
        }

        return true;
    }

    /// <summary>The last frame of the placed, non-star token before <paramref name="index" />, or -1.</summary>
    private static int PlacedEnd(TokenSpan[] spans, bool[] skipped, IReadOnlyList<int> tokens, int starId, int index)
    {
        for (var k = index - 1; k >= 0; k--)
            if (!skipped[k] && tokens[k] != starId) return spans[k].EndFrame;

        return -1;
    }

    /// <summary>The first frame of the placed, non-star token after <paramref name="index" />, or <paramref name="endFrame" />.</summary>
    private static int PlacedStart(TokenSpan[] spans, bool[] skipped, IReadOnlyList<int> tokens, int starId, int index, int endFrame)
    {
        for (var k = index + 1; k < spans.Length; k++)
            if (!skipped[k] && tokens[k] != starId) return spans[k].StartFrame;

        return endFrame;
    }
}
