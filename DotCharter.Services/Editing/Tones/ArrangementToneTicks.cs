using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Tones;

/// <summary>
///     Ticks tones for an arrangement: adds them to <see cref="Arrangement.ToneNames" />, the list of tones it uses.
///     Export picks the Rocksmith slots from that list (<see cref="ToneSlotPlanner" />), so nothing here writes Base or
///     A to D. A tone change naming an unticked tone ticks it in the same undo step.
/// </summary>
public static class ArrangementToneTicks
{
    /// <summary>
    ///     The undoable step that ticks every name in <paramref name="toneNames" /> the arrangement does not use yet, or
    ///     null when all of them are ticked already. The arrangement is left as it was; the action's <c>Execute</c> ticks.
    /// </summary>
    public static IChartAction? TickAction(Arrangement arrangement, params IEnumerable<string?> toneNames)
    {
        var before = ToneSlotAssignment.Capture(arrangement);
        var names = before.ToneNames.ToList();
        foreach (var name in toneNames)
        {
            if (string.IsNullOrWhiteSpace(name) || ToneSlotPlanner.IsTicked(arrangement, name)) continue;
            if (names.Any(n => ToneKeyEdits.Same(n, name))) continue;
            names.Add(name.Trim());
        }

        return names.Count == before.ToneNames.Count
            ? null
            : new AssignArrangementTonesAction(arrangement, before, before with { ToneNames = names });
    }

    /// <summary>
    ///     The tones the arrangement uses, as the Tone designer and the tone change picker list them: its default first,
    ///     then the ticked ones in their order. Trimmed; each name once.
    /// </summary>
    public static IReadOnlyList<string> Ticked(Arrangement arrangement)
    {
        var result = new List<string>();
        var plannedBase = ToneSlotPlanner.Plan(arrangement).Base;
        foreach (var name in arrangement.ToneNames.Prepend(arrangement.StartingTone).Prepend(arrangement.ToneBase).Prepend(plannedBase))
        {
            if (string.IsNullOrWhiteSpace(name) || result.Any(n => ToneKeyEdits.Same(n, name))) continue;
            if (ToneSlotPlanner.IsTicked(arrangement, name) || ToneKeyEdits.Same(name, plannedBase)) result.Add(name.Trim());
        }

        return result;
    }

    /// <summary>True when <paramref name="toneName" /> is the arrangement's default tone (the slot plan's Base).</summary>
    public static bool IsDefault(Arrangement arrangement, string? toneName) =>
        !string.IsNullOrWhiteSpace(toneName) && ToneKeyEdits.Same(ToneSlotPlanner.Plan(arrangement).Base, toneName);

    /// <summary>Why <paramref name="toneName" /> cannot be unticked, or <see cref="ToneUntickRefusal.None" />.</summary>
    public static ToneUntickRefusal UntickRefusal(Arrangement arrangement, string toneName)
    {
        if (arrangement.ToneChanges.Any(c => ToneKeyEdits.Same(c.ToneName, toneName))) return ToneUntickRefusal.UsedByToneChanges;
        return IsDefault(arrangement, toneName) ? ToneUntickRefusal.IsDefault : ToneUntickRefusal.None;
    }

    /// <summary>
    ///     The undoable step that unticks <paramref name="toneName" />: out of the ticked list, and out of the old A to D
    ///     entries and the starting tone that would keep it named. Null when it is not ticked or
    ///     <see cref="UntickRefusal" /> refuses: a tone the chart still needs is never dropped silently.
    /// </summary>
    public static IChartAction? UntickAction(Arrangement arrangement, string toneName)
    {
        if (!ToneSlotPlanner.IsTicked(arrangement, toneName) || UntickRefusal(arrangement, toneName) != ToneUntickRefusal.None) return null;
        var before = ToneSlotAssignment.Capture(arrangement);
        string Keep(string slot) => ToneKeyEdits.Same(slot, toneName) ? "" : slot;
        var after = before with
        {
            ToneA = Keep(before.ToneA),
            ToneB = Keep(before.ToneB),
            ToneC = Keep(before.ToneC),
            ToneD = Keep(before.ToneD),
            StartingTone = ToneKeyEdits.Same(before.StartingTone, toneName) ? before.ToneBase : before.StartingTone,
            ToneNames = [.. before.ToneNames.Where(n => !ToneKeyEdits.Same(n, toneName))]
        };
        return new AssignArrangementTonesAction(arrangement, before, after);
    }

    /// <summary>
    ///     The undoable step that makes <paramref name="toneName" /> the default (Base and starting tone), ticking it when it
    ///     was not. The old default stays ticked. Null when it is the default already.
    /// </summary>
    public static IChartAction? DefaultAction(Arrangement arrangement, string toneName)
    {
        if (string.IsNullOrWhiteSpace(toneName) || (IsDefault(arrangement, toneName) && ToneKeyEdits.Same(arrangement.ToneBase, toneName))) return null;
        var before = ToneSlotAssignment.Capture(arrangement);
        var names = before.ToneNames.ToList();
        foreach (var name in new[] { ToneSlotPlanner.Plan(arrangement).Base, toneName })
        {
            if (!string.IsNullOrWhiteSpace(name) && !names.Any(n => ToneKeyEdits.Same(n, name))) names.Add(name.Trim());
        }

        var trimmed = toneName.Trim();
        return new AssignArrangementTonesAction(arrangement, before, before with { ToneBase = trimmed, StartingTone = trimmed, ToneNames = names });
    }
}

/// <summary>Why a tone cannot be unticked for an arrangement.</summary>
public enum ToneUntickRefusal
{
    None,

    /// <summary>A tone change of the arrangement still switches to it.</summary>
    UsedByToneChanges,

    /// <summary>It is the arrangement's default tone: star another one first.</summary>
    IsDefault
}
