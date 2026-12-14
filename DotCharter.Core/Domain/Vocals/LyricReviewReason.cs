namespace DotCharter.Core.Domain.Vocals;

/// <summary>Why an automatically placed syllable needs a human timing review.</summary>
[Flags]
public enum LyricReviewReason
{
    None = 0,
    LowScore = 1,
    Interpolated = 2,
    CapHit = 4,
    Compressed = 8,
    Gap = 16,
    Repaired = 32,

    /// <summary>
    ///     Part of a stretch the two listening models placed far apart: neither could hear it
    ///     clearly, so the whole stretch may sit in the wrong spot.
    /// </summary>
    Unplaced = 64
}
