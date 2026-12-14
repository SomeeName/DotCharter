// LiveDetectionEntry: one line of the Live Play detection monitor.

namespace DotCharter.Services.Audio.LivePlay;

/// <summary>One line of the detection monitor. Immutable; colored by kind.
/// <paramref name="IsUnsure"/>: a miss the detector found evidence for and still called a
/// miss (<see cref="LiveDetectionCertainty.IsUnsureMiss"/>) — it wears the "low confidence" hint.</summary>
public sealed record LiveDetectionEntry(string Text, bool IsHit, bool IsMiss, bool IsUnsure = false);
