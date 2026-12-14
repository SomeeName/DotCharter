namespace DotCharter.Services.Editing.Validation.Rules;

/// <summary>
///     D131, once per arrangement: chord names longer than <see cref="ChordNameLimit" /> keeps. The export cuts such
///     a name to fit the chord record, so the game would show something other than what was typed. The message shows up to three
///     names with the form the export writes, then a count, so one finding stays small.
/// </summary>
public sealed class ChordNameLengthRule : IArrangementRule
{
    private const int MaxShown = 3;
    private const int MaxShownLength = 60;

    private static string Clip(string name) => name.Length <= MaxShownLength ? name : name[..MaxShownLength] + "...";

    public void Validate(ArrangementValidationContext context, ICollection<ArrangementIssue> issues)
    {
        var cut = context.Arrangement.ChordTemplates
            .Select(t => t.Name)
            .Where(ChordNameLimit.Exceeds)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (cut.Count == 0) return;
        // One finding per arrangement shows up in every measure read, so it stays short: a few examples, then a count.
        var shown = cut.Take(MaxShown).Select(n => $"\"{Clip(n)}\" -> \"{ChordNameLimit.Export(n)}\"").ToList();
        if (cut.Count > MaxShown) shown.Add($"and {cut.Count - MaxShown} more");
        issues.Add(ArrangementIssues.Make(ArrangementIssueType.ChordNameTooLong, "Validation_ChordNameTooLong",
            args: [string.Join(", ", shown), ChordNameLimit.MaxBytes]));
    }
}
