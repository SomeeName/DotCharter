using DotCharter.Core.Domain.Project;

namespace DotCharter.Core.Charts;

/// <summary>
///     The tone slots an export writes for one arrangement, worked out by <see cref="ToneSlotPlanner.Plan" />.
///     <see cref="Base" /> is the arrangement's default tone. <see cref="Slots" /> are Tone_A, Tone_B and so on, at most
///     <see cref="MaxSlots" />. <see cref="Unslotted" /> are the tones left over after slot Z is taken:
///     they get no slot, so the game never switches to them.
/// </summary>
public sealed record ToneSlotPlan(string Base, IReadOnlyList<string> Slots, IReadOnlyList<string> Unslotted)
{
    /// <summary>Tone_A to Tone_Z: the most slots the Extended Range mod switches.</summary>
    public const int MaxSlots = 26;

    /// <summary>Tone_A to Tone_D: the slots the game switches without the mod. The RS XML and RSCP formats hold only these.</summary>
    public const int ClassicSlotCount = 4;

    /// <summary>The most tones an arrangement can switch between without the mod: the default plus A to D.</summary>
    public const int TonesWithoutMod = 5;

    /// <summary>The first four slots (A to D), the part the RS XML and RSCP formats can hold.</summary>
    public IReadOnlyList<string> ClassicSlots => [.. Slots.Take(ClassicSlotCount)];

    /// <summary>How many different tones the arrangement switches between: the default and every tone a change names.</summary>
    public int SwitchedToneCount
    {
        get
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in Slots.Concat(Unslotted).Prepend(Base))
            {
                if (!string.IsNullOrWhiteSpace(name)) seen.Add(name.Trim());
            }

            return seen.Count;
        }
    }

    /// <summary>True when the tones after the 5th only switch with the Extended Range mod.</summary>
    public bool NeedsExtendedRange => SwitchedToneCount > TonesWithoutMod;

    /// <summary>The slot letter for a 0-based slot index: 0 is "A", 25 is "Z".</summary>
    public static string SlotLetter(int index) =>
        index is >= 0 and < MaxSlots ? ((char)('A' + index)).ToString() : throw new ArgumentOutOfRangeException(nameof(index));
}

/// <summary>
///     Decides which tone goes in which Rocksmith slot. Charters only say which tones an arrangement uses
///     (<see cref="Arrangement.ToneNames" />) and which one is the default (<see cref="Arrangement.ToneBase" />); every
///     writer asks this planner for the slots instead of reading <c>ToneA</c> to <c>ToneD</c>.
///     <list type="number">
///         <item>Base is the default tone (falling back to the starting tone, then the first tone change).</item>
///         <item>Then the old A to D entries that are still ticked or used by a tone change, in their old order, so
///         an imported chart exports the same A to D it came with.</item>
///         <item>Then every other tone the tone changes use, in the order the song first reaches it.</item>
///     </list>
///     Past <see cref="ToneSlotPlan.MaxSlots" /> the rest go in <see cref="ToneSlotPlan.Unslotted" />. Pure: it reads the
///     arrangement and changes nothing.
/// </summary>
public static class ToneSlotPlanner
{
    /// <summary>The slot plan for <paramref name="arrangement" />.</summary>
    public static ToneSlotPlan Plan(Arrangement arrangement)
    {
        ArgumentNullException.ThrowIfNull(arrangement);

        var used = new List<string>();
        foreach (var change in arrangement.ToneChanges.OrderBy(c => c.Position))
        {
            if (!string.IsNullOrWhiteSpace(change.ToneName) && !Contains(used, change.ToneName))
                used.Add(change.ToneName);
        }

        var ordered = new List<string>();
        foreach (var old in new[] { arrangement.ToneA, arrangement.ToneB, arrangement.ToneC, arrangement.ToneD })
        {
            if (string.IsNullOrWhiteSpace(old) || Contains(ordered, old)) continue;
            if (Contains(used, old)) ordered.Add(Spelling(used, old));
            else if (Contains(arrangement.ToneNames, old)) ordered.Add(old.Trim());
        }

        foreach (var name in used)
        {
            if (!Contains(ordered, name)) ordered.Add(name);
        }

        var toneBase = FirstNonBlank(arrangement.ToneBase, arrangement.StartingTone, used.FirstOrDefault());
        return new ToneSlotPlan(toneBase, [.. ordered.Take(ToneSlotPlan.MaxSlots)], [.. ordered.Skip(ToneSlotPlan.MaxSlots)]);
    }

    /// <summary>
    ///     Ticks every tone the arrangement names anywhere (default, starting tone, the old A to D entries, any tone
    ///     change) in <see cref="Arrangement.ToneNames" />, so a project saved before tones were ticked loses none.
    ///     Returns how many names it added; the existing ones keep their order.
    /// </summary>
    public static int TickNamedTones(Arrangement arrangement)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        var added = 0;
        string[] named = [arrangement.ToneBase, arrangement.StartingTone, arrangement.ToneA, arrangement.ToneB, arrangement.ToneC, arrangement.ToneD];
        foreach (var name in named.Concat(arrangement.ToneChanges.OrderBy(c => c.Position).Select(c => c.ToneName)))
        {
            if (string.IsNullOrWhiteSpace(name) || Contains(arrangement.ToneNames, name)) continue;
            arrangement.ToneNames.Add(name.Trim());
            added++;
        }

        return added;
    }

    /// <summary>True when <paramref name="toneName" /> is ticked for the arrangement (or is its default). Blank is false.</summary>
    public static bool IsTicked(Arrangement arrangement, string? toneName) =>
        !string.IsNullOrWhiteSpace(toneName) &&
        (Contains(arrangement.ToneNames, toneName) || Same(arrangement.ToneBase, toneName) || Same(arrangement.StartingTone, toneName));

    private static bool Contains(IEnumerable<string> names, string name) => names.Any(n => Same(n, name));

    private static bool Same(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) &&
        string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    // The tone changes' own spelling, so a writer that matches change names to slots finds them.
    private static string Spelling(List<string> used, string name) => used.First(n => Same(n, name));

    private static string FirstNonBlank(params string?[] names) => names.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "";
}
