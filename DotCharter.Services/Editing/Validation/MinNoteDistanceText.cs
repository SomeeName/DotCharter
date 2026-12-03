using DotCharter.Core.Linking;

namespace DotCharter.Services.Editing.Validation;

/// <summary>
///     The user's minimum note distance setting as a finding names it ("1/64 measure", "1/16 beat",
///     "10 ms"), and the way back from that text to the setting. The D15 and D90 checks put it in
///     their message, and their fixes read it back with <see cref="GapOf" />, so a fix always trims
///     to the very gap its warning asked for, even when the setting changed in between.
/// </summary>
public static class MinNoteDistanceText
{
    private const string MeasureKey = "Validation_MinNoteDistanceMeasure";
    private const string BeatKey = "Validation_MinNoteDistanceBeat";
    private const string MillisecondsKey = "Validation_MinNoteDistanceMilliseconds";

    /// <summary>The setting, spelled the way the settings page spells it.</summary>
    public static IssueTextRef Of(SpacingGap spacing) => spacing.Mode switch
    {
        SpacingGapMode.Milliseconds => new IssueTextRef(MillisecondsKey, [spacing.Milliseconds]),
        SpacingGapMode.BeatFraction => new IssueTextRef(BeatKey, [spacing.EffectiveDivisor]),
        _ => new IssueTextRef(MeasureKey, [spacing.EffectiveDivisor])
    };

    /// <summary>The setting a finding named, or null when its message names none.</summary>
    public static SpacingGap? GapOf(ArrangementIssue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        foreach (var arg in issue.MessageArgs ?? [])
        {
            if (arg is not IssueTextRef { Args: [var value] } text) continue;
            switch (text.Key)
            {
                case MillisecondsKey when value is double ms:
                    return new SpacingGap(SpacingGapMode.Milliseconds, 0, ms);
                case BeatKey when value is int divisor:
                    return new SpacingGap(SpacingGapMode.BeatFraction, divisor, 0);
                case MeasureKey when value is int divisor:
                    return new SpacingGap(SpacingGapMode.MeasureFraction, divisor, 0);
            }
        }

        return null;
    }
}
