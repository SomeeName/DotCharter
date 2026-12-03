using DotCharter.Services.Editing.Tones;
using DotCharter.Services.Export.Rocksmith;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The tone slots of an arrangement with only the named ones changed. The starting tone follows the base and the
///     declared names follow the slots, as the Tone Designer writes them, but only where the proposal touches them.
/// </summary>
internal static class ToneSlotsEdit
{
    public static ToneSlotAssignment Apply(ToneSlotAssignment before, ToneSlotsProposal slots)
    {
        var after = before with
        {
            ToneBase = slots.Base ?? before.ToneBase,
            StartingTone = slots.Base ?? before.StartingTone,
            ToneA = slots.A ?? before.ToneA,
            ToneB = slots.B ?? before.ToneB,
            ToneC = slots.C ?? before.ToneC,
            ToneD = slots.D ?? before.ToneD
        };
        return after with { ToneNames = Names(before, after) };
    }

    /// <summary>The slots that differ, named Base and A to D.</summary>
    public static IReadOnlyList<ToneProposalChange> Changes(ToneSlotAssignment before, ToneSlotAssignment after) =>
    [
        .. Named(before).Zip(Named(after))
            .Where(p => !string.Equals(p.First.Key, p.Second.Key, StringComparison.Ordinal))
            .Select(p => new ToneProposalChange(ToneChangeKind.Slot, p.First.Slot, p.First.Key, p.Second.Key))
    ];

    /// <summary>A placed tone that has one of Rocksmith's four slots now and would have none after; null when there is none.</summary>
    public static string? CutOff(Arrangement arrangement, ToneSlotAssignment after)
    {
        var probe = new Arrangement();
        after.ApplyTo(probe);
        foreach (var change in arrangement.ToneChanges) probe.ToneChanges.Add(new ToneChange { Position = change.Position, ToneName = change.ToneName });
        var slotsBefore = RsToneSlots.Resolve(arrangement).Slots;
        var slotsAfter = RsToneSlots.Resolve(probe).Slots;
        return arrangement.ToneChanges.Select(c => c.ToneName)
            .FirstOrDefault(name => slotsBefore.Contains(name) && !slotsAfter.Contains(name));
    }

    private static IEnumerable<(string Slot, string Key)> Named(ToneSlotAssignment s) =>
        [("Base", s.ToneBase), ("A", s.ToneA), ("B", s.ToneB), ("C", s.ToneC), ("D", s.ToneD)];

    private static IReadOnlyList<string> Names(ToneSlotAssignment before, ToneSlotAssignment after)
    {
        var old = Derived(before);
        var now = Derived(after);
        if (old.SequenceEqual(now, StringComparer.Ordinal)) return before.ToneNames;
        if (before.ToneNames.SequenceEqual(old, StringComparer.Ordinal)) return now;
        // An imported list that is not simply the slots keeps its own names and order.
        var names = before.ToneNames.Where(n => !Has(old, n) || Has(now, n)).ToList();
        names.AddRange(now.Where(n => !Has(names, n)).ToList());
        return names;
    }

    private static bool Has(IEnumerable<string> names, string name) => names.Any(n => ToneKeyEdits.Same(n, name));

    private static IReadOnlyList<string> Derived(ToneSlotAssignment s) =>
        ToneSlotAssignment.FromSlots(s.ToneBase, s.ToneA, s.ToneB, s.ToneC, s.ToneD).ToneNames;
}
