// One read of a paused run for the pause header. Empty means no judged run: the row hides rather than print zeroes.

using DotCharter.Presentation.Shared;

namespace DotCharter.Presentation.Screens.PlayMode;

public sealed record PausedRunFacts
{
    public static readonly PausedRunFacts Empty = new();

    public string AccuracyLabel { get; init; } = "";
    public string StreakLabel { get; init; } = "";
    public string ScoreLabel { get; init; } = "";

    /// <summary>The section the playhead is inside, or empty before the first one.</summary>
    public string SectionLabel { get; init; } = "";

    public bool HasSection => SectionLabel.Length > 0;

    public string ElapsedLabel { get; init; } = "";
    public string TotalLabel { get; init; } = "";

    public bool HasRun { get; init; }

    /// <summary>Sections are ordered and half-open; before the first one no section prints.</summary>
    public static PausedRunFacts Capture(double accuracyPercent, int streak, long score,
        IEnumerable<(string Name, double StartMs, double EndMs)> sections, double nowMs, double totalMs)
    {
        var section = "";
        foreach (var (name, startMs, endMs) in sections)
        {
            if (nowMs >= startMs && nowMs < endMs)
            {
                section = name;
                break;
            }
        }

        return new PausedRunFacts
        {
            AccuracyLabel = PercentText.Format(accuracyPercent / 100.0, 1),
            StreakLabel = streak.ToString("N0"),
            ScoreLabel = score.ToString("N0"),
            SectionLabel = section,
            ElapsedLabel = FormatClock(nowMs),
            TotalLabel = FormatClock(totalMs),
            HasRun = true
        };
    }

    public static string FormatClock(double ms)
    {
        if (ms <= 0) return "0:00";
        var total = (int)Math.Round(ms / 1000.0);
        return $"{total / 60}:{total % 60:00}";
    }
}
