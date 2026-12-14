using DotCharter.Core.Domain.Vocals;

namespace DotCharter.Analysis.Lyrics;

/// <summary>
///     Finds the stretches the aligner could not place: several syllables in a row that
///     the model barely heard. One doubtful syllable is common and usually sits fine; a run of
///     them is a part of the song the sheet and the singing do not match (a wordless "la la" the
///     sheet leaves out, a backing line written after the line it overlaps), and there the
///     placement is a guess.
///     <para>
///         Measured on a hand-corrected 313-syllable chart (fast, English and romaji mixed):
///         the per-syllable low score flagged 125 syllables, 14 of them more than a beat off
///         (11 %); a run of at least <see cref="MinRun" /> under <see cref="MaxConfidence" />
///         flags 32, 13 of them more than a beat off (41 %), and still catches 13 of the 17.
///         Disagreement between the two heads' paths was tried first and flagged none of them.
///     </para>
/// </summary>
public static class LyricUnplacedStretch
{
    /// <summary>A syllable this weakly heard counts toward a stretch.</summary>
    public const double MaxConfidence = 0.02;

    /// <summary>Fewest such syllables in a row that make a stretch.</summary>
    public const int MinRun = 4;

    /// <summary>Adds <see cref="LyricReviewReason.Unplaced" /> to every syllable of a stretch.</summary>
    public static AlignedSyllable[] Mark(IReadOnlyList<AlignedSyllable> placed)
    {
        ArgumentNullException.ThrowIfNull(placed);
        var result = placed.ToArray();
        var start = 0;
        while (start < result.Length)
        {
            var end = start;
            while (end < result.Length && result[end].Confidence < MaxConfidence) end++;
            if (end - start >= MinRun)
            {
                for (var i = start; i < end; i++)
                    result[i] = result[i] with { ReviewReasons = result[i].ReviewReasons | LyricReviewReason.Unplaced };
            }

            start = Math.Max(end, start + 1);
        }

        return result;
    }
}
