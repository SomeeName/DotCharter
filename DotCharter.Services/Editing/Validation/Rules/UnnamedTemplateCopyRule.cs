using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Services.Editing.Validation.Rules;

/// <summary>
///     D113, once per arrangement: chords whose repeat an unnamed copy of a named chord shape breaks
///     (<see cref="UnnamedTemplateCopies" />). The export writes the copy as another chord, so such a chord shows in
///     full instead of as the game's repeat box. Copies on chords that are not repeats anyway are intended ("Name
///     only the first chord of a hand shape") and not flagged. The Issues tab's fix moves only the flagged chords.
/// </summary>
public sealed class UnnamedTemplateCopyRule : IArrangementRule
{
    public void Validate(ArrangementValidationContext context, ICollection<ArrangementIssue> issues)
    {
        var copies = UnnamedTemplateCopies.Find(context.Arrangement, context.Beats);
        if (copies.Count == 0) return;
        var names = string.Join(", ", copies.Select(c => c.Named.Name).Distinct(StringComparer.Ordinal));
        issues.Add(ArrangementIssues.Make(ArrangementIssueType.UnnamedTemplateCopy, "Validation_UnnamedTemplateCopy",
            args: [names]));
    }
}
