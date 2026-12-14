using DotCharter.Services.Editing.Tones;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     An arrangement's tones (the ticked list) and default with only the named parts changed. The starting tone follows
///     the default. A to D are left alone: export picks the slots (<see cref="ToneSlotPlanner" />).
/// </summary>
internal static class ToneSlotsEdit
{
    /// <summary>The review-row subject for the ticked list.</summary>
    public const string TonesSubject = "Tones";

    public static ToneSlotAssignment Apply(ToneSlotAssignment before, ArrangementTonesProposal proposal)
    {
        var after = before with
        {
            ToneBase = proposal.Default ?? before.ToneBase,
            StartingTone = proposal.Default ?? before.StartingTone,
            ToneNames = proposal.Tones is { } tones ? [.. tones.Select(t => t.Trim())] : before.ToneNames
        };

        // A new default is always one of the arrangement's tones.
        if (proposal.Default is { Length: > 0 } && !after.ToneNames.Any(n => ToneKeyEdits.Same(n, after.ToneBase)))
            after = after with { ToneNames = [.. after.ToneNames, after.ToneBase] };
        return after;
    }

    /// <summary>The default when it moves, then one row per tone ticked or unticked.</summary>
    public static IReadOnlyList<ToneProposalChange> Changes(ToneSlotAssignment before, ToneSlotAssignment after)
    {
        var changes = new List<ToneProposalChange>();
        if (!string.Equals(before.ToneBase, after.ToneBase, StringComparison.Ordinal))
            changes.Add(new ToneProposalChange(ToneChangeKind.Slot, "Base", before.ToneBase, after.ToneBase));
        changes.AddRange(after.ToneNames.Where(n => !Has(before.ToneNames, n))
            .Select(n => new ToneProposalChange(ToneChangeKind.Slot, TonesSubject, "", n)));
        changes.AddRange(before.ToneNames.Where(n => !Has(after.ToneNames, n))
            .Select(n => new ToneProposalChange(ToneChangeKind.Slot, TonesSubject, n, "")));
        return changes;
    }

    /// <summary>A tone a tone change names that the proposal would untick; null when there is none.</summary>
    public static string? CutOff(Arrangement arrangement, ToneSlotAssignment after) =>
        arrangement.ToneChanges.Select(c => c.ToneName)
            .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name) && !Has(after.ToneNames, name) && !ToneKeyEdits.Same(after.ToneBase, name));

    private static bool Has(IEnumerable<string> names, string name) => names.Any(n => ToneKeyEdits.Same(n, name));
}
