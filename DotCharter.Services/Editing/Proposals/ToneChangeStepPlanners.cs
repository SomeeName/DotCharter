using System.Globalization;
using DotCharter.Services.Editing.Tones;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     What the tone-change steps share: the arrangement, the changes they name, the tone and its slot, and where a
///     place lands on the grid. Tone changes are counted in time order (<see cref="Ordered" />), the order
///     <c>get_tone_changes</c> lists them in.
/// </summary>
internal static class ToneChangeStepPlan
{
    /// <summary>The arrangement's tone changes in time order; changes at one position keep their stored order.</summary>
    public static List<ToneChange> Ordered(Arrangement arrangement) => [.. arrangement.ToneChanges.OrderBy(c => c.Position)];

    public static Arrangement? Resolve(ChartProject project, ChartArrangementTarget target, out ChartOperationStepPlan? refusal)
    {
        var arrangement = target.Resolve(project);
        refusal = arrangement is null
            ? ChartOperationStepPlan.Refused(Codes.UnknownArrangement, $"there is no arrangement {target.Index} named \"{target.Name}\"")
            : arrangement.ArrangementType == ArrangementType.Vocal
                ? ChartOperationStepPlan.Refused(Codes.StepFailed, $"\"{target.Name}\" is vocals and has no tone changes")
                : null;
        return refusal is null ? arrangement : null;
    }

    /// <summary>The changes <paramref name="picks" /> name, each once, or null with the refusal.</summary>
    public static List<ToneChange>? Pick(Arrangement arrangement, IList<BeatMarker> beats, IReadOnlyList<ToneChangePick> picks,
        out ChartOperationStepPlan? refusal)
    {
        refusal = null;
        if (picks.Count == 0)
        {
            refusal = ChartOperationStepPlan.Refused(Codes.Malformed, "the step names no tone change");
            return null;
        }

        var ordered = Ordered(arrangement);
        var found = new List<ToneChange>();
        foreach (var pick in picks)
        {
            var change = One(ordered, beats, pick, out var what);
            if (change is null)
            {
                refusal = ChartOperationStepPlan.Refused(what is null ? Codes.Malformed : Codes.UnknownToneChange, what is null
                    ? "a tone change is named by exactly one of index and position"
                    : $"\"{arrangement.Name}\" has no tone change {what}; see get_tone_changes");
                return null;
            }

            if (!found.Contains(change)) found.Add(change);
        }

        return found;
    }

    /// <summary>
    ///     The project tone <paramref name="tone" /> names, by key, and the action that ticks it for the arrangement when
    ///     the arrangement does not use it yet; null with the refusal when the project has no such tone.
    /// </summary>
    public static string? Tone(ChartProject project, Arrangement arrangement, string tone, out IChartAction? declaration,
        out ChartOperationStepPlan? refusal)
    {
        declaration = null;
        refusal = null;
        var definition = project.ToneDefinitions.FirstOrDefault(d => !string.IsNullOrWhiteSpace(tone) && ToneKeyEdits.Same(d.Key, tone.Trim()));
        if (definition is null)
        {
            refusal = ChartOperationStepPlan.Refused(Codes.UnknownTone, $"the project has no tone with the key \"{tone}\"; see get_tones");
            return null;
        }

        var key = definition.Key;
        // A tone change to a tone the arrangement does not use ticks it in the same undo step; export picks the slot.
        declaration = ArrangementToneTicks.TickAction(arrangement, key);
        return key;
    }

    /// <summary>Where <paramref name="place" /> lands on the grid, or null with the refusal when it is malformed or outside the song.</summary>
    public static FractionalPosition? Place(ChartProject project, ToneChangePlace place, double songLengthMs, out ChartOperationStepPlan? refusal)
    {
        refusal = null;
        var beats = project.Beats;
        if ((place.Position is null) == (place.Ms is null) || place.Ms is { } bad && !double.IsFinite(bad) || beats.Count == 0)
        {
            refusal = ChartOperationStepPlan.Refused(Codes.Malformed, "a place is exactly one of a position and a time in ms, on a chart with beats");
            return null;
        }

        var position = place.Position ?? TimelineMath.PositionFromMs(place.Ms!.Value, beats);
        var ms = place.Ms ?? position.GetPositionMs(beats);
        var end = songLengthMs > 0 ? songLengthMs : beats[^1].Time;
        if (position < FractionalPosition.Zero || ms < 0 || ms > end)
        {
            refusal = ChartOperationStepPlan.Refused(Codes.OutsideSong, string.Create(CultureInfo.InvariantCulture,
                $"{ms:0.#} ms is outside the song (0 to {end:0.#} ms)"));
            return null;
        }

        return position;
    }

    /// <summary>The changes as a composite, or the one action alone.</summary>
    public static IChartAction Of(List<IChartAction> actions) => actions.Count == 1 ? actions[0] : new CompositeAction(actions);

    private static ToneChange? One(List<ToneChange> ordered, IList<BeatMarker> beats, ToneChangePick pick, out string? what)
    {
        what = null;
        if ((pick.Index is null) == (pick.Position is null)) return null;
        if (pick.Index is { } index)
        {
            what = string.Create(CultureInfo.InvariantCulture, $"at index {index}");
            return index >= 0 && index < ordered.Count ? ordered[index] : null;
        }

        var at = pick.Position!.Value;
        what = $"at {at}";
        // The exact position first; else the one the time matches as the I30 check matches times.
        return ordered.FirstOrDefault(c => c.Position == at) ?? (beats.Count == 0
            ? null
            : ordered.FirstOrDefault(c => ValidationTimeMatch.Coincide(c.Position.GetPositionMs(beats), at.GetPositionMs(beats))));
    }
}

/// <summary>The <see cref="SetToneChangeToneStep" /> on the allow-list: the changes point at the tone (<see cref="RetargetToneChangesAction" />).</summary>
internal sealed class SetToneChangeToneStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetToneChangeToneStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var set = (SetToneChangeToneStep)step;
        if (ToneChangeStepPlan.Resolve(project, set.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        if (ToneChangeStepPlan.Pick(arrangement, project.Beats, set.Changes, out refusal) is not { } changes) return refusal!;

        if (ToneChangeStepPlan.Tone(project, arrangement, set.Tone, out var declaration, out refusal) is not { } key) return refusal!;
        var changed = changes.Count(c => !string.Equals(c.ToneName, key, StringComparison.Ordinal));
        if (changed == 0) return ChartOperationStepPlan.Refused(Codes.NoChange, $"every named tone change already switches to \"{key}\"");

        var retarget = new RetargetToneChangesAction(changes, key);
        List<IChartAction> actions = declaration is null ? [retarget] : [declaration, retarget];
        return new ChartOperationStepPlan(ToneChangeStepPlan.Of(actions), changed + (declaration is null ? 0 : 1), null);
    }
}

/// <summary>The <see cref="AddToneChangeStep" /> on the allow-list: one new change, never on top of another (<see cref="AddToneChangesAction" />).</summary>
internal sealed class AddToneChangeStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(AddToneChangeStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var add = (AddToneChangeStep)step;
        if (ToneChangeStepPlan.Resolve(project, add.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        if (ToneChangeStepPlan.Place(project, add.At, add.SongLengthMs, out refusal) is not { } at) return refusal!;

        var ms = at.GetPositionMs(project.Beats);
        if (arrangement.ToneChanges.FirstOrDefault(c => ValidationTimeMatch.Coincide(c.Position.GetPositionMs(project.Beats), ms)) is { } there)
            return ChartOperationStepPlan.Refused(Codes.Conflict, $"a tone change to \"{there.ToneName}\" is already there; use setToneChangeTone");

        if (ToneChangeStepPlan.Tone(project, arrangement, add.Tone, out var declaration, out refusal) is not { } key) return refusal!;
        var adding = new AddToneChangesAction(arrangement.ToneChanges, [new ToneChange { Position = at, ToneName = key }]);
        List<IChartAction> actions = declaration is null ? [adding] : [declaration, adding];
        return new ChartOperationStepPlan(ToneChangeStepPlan.Of(actions), actions.Count, null);
    }
}

/// <summary>
///     The <see cref="MoveToneChangeStep" /> on the allow-list: the Tone row drag's rule (<see cref="ToneChangeDrag.IsLegal" />)
///     and its action (<see cref="MoveToneChangeAction" />).
/// </summary>
internal sealed class MoveToneChangeStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(MoveToneChangeStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var move = (MoveToneChangeStep)step;
        if (ToneChangeStepPlan.Resolve(project, move.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        if (ToneChangeStepPlan.Pick(arrangement, project.Beats, [move.Change], out refusal) is not [var change]) return refusal!;
        if (ToneChangeStepPlan.Place(project, move.To, move.SongLengthMs, out refusal) is not { } to) return refusal!;

        if (to == change.Position) return ChartOperationStepPlan.Refused(Codes.NoChange, "the tone change is already there");
        var drag = new ToneChangeDrag([.. arrangement.ToneChanges], [change]);
        return drag.IsLegal(to - change.Position, project.Beats)
            ? new ChartOperationStepPlan(new MoveToneChangeAction(change, to), 1, null)
            : ChartOperationStepPlan.Refused(Codes.Conflict,
                "the move would pass or land on another tone change; move that one too, or remove it first");
    }
}

/// <summary>The <see cref="RemoveToneChangesStep" /> on the allow-list (<see cref="RemoveToneChangesAction" />).</summary>
internal sealed class RemoveToneChangesStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(RemoveToneChangesStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var remove = (RemoveToneChangesStep)step;
        if (ToneChangeStepPlan.Resolve(project, remove.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        return ToneChangeStepPlan.Pick(arrangement, project.Beats, remove.Changes, out refusal) is { } changes
            ? new ChartOperationStepPlan(new RemoveToneChangesAction(arrangement.ToneChanges, changes), changes.Count, null)
            : refusal!;
    }
}

/// <summary>
///     The <see cref="ReplaceToneInArrangementStep" /> on the allow-list: the slots and tone list through
///     <see cref="ToneKeyEdits.Replace" /> (as a rename does, for one arrangement), the tone changes through
///     <see cref="RetargetToneChangesAction" />, and a change left switching to the tone already playing removed.
/// </summary>
internal sealed class ReplaceToneInArrangementStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(ReplaceToneInArrangementStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var replace = (ReplaceToneInArrangementStep)step;
        if (ToneChangeStepPlan.Resolve(project, replace.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        if (string.IsNullOrWhiteSpace(replace.From)) return ChartOperationStepPlan.Refused(Codes.Malformed, "the step names no tone to replace (fromTone)");
        var to = project.ToneDefinitions.FirstOrDefault(d => !string.IsNullOrWhiteSpace(replace.To) && ToneKeyEdits.Same(d.Key, replace.To));
        if (to is null)
            return ChartOperationStepPlan.Refused(Codes.UnknownTone, $"the project has no tone with the key \"{replace.To}\"; see get_tones");
        if (ToneKeyEdits.Same(replace.From, to.Key))
            return ChartOperationStepPlan.Refused(Codes.NoChange, "the tone would be replaced by itself");

        var before = ToneSlotAssignment.Capture(arrangement);
        var after = OneSlotEach(ToneKeyEdits.Replace(before, replace.From, to.Key));
        var retargeted = arrangement.ToneChanges.Where(c => ToneKeyEdits.Same(c.ToneName, replace.From)).ToList();
        if (before.SameAs(after) && retargeted.Count == 0)
            return ChartOperationStepPlan.Refused(Codes.UnknownTone, $"\"{arrangement.Name}\" does not use the tone \"{replace.From}\"; see get_tone_slots");
        if (retargeted.Count > 0 && !after.ToneNames.Contains(to.Key, StringComparer.OrdinalIgnoreCase))
            after = after with { ToneNames = [.. after.ToneNames, to.Key] };

        var dropped = Redundant(arrangement, after.ToneBase, replace.From, to.Key);
        var actions = new List<IChartAction>();
        if (!before.SameAs(after)) actions.Add(new AssignArrangementTonesAction(arrangement, before, after));
        var kept = retargeted.Except(dropped).ToList();
        if (kept.Count > 0) actions.Add(new RetargetToneChangesAction(kept, to.Key));
        if (dropped.Count > 0) actions.Add(new RemoveToneChangesAction(arrangement.ToneChanges, dropped));
        return new ChartOperationStepPlan(ToneChangeStepPlan.Of(actions), (before.SameAs(after) ? 0 : 1) + kept.Count + dropped.Count, null);
    }

    // A tone that now sits in two of the slots A to D keeps the first one; the other is cleared (D24).
    private static ToneSlotAssignment OneSlotEach(ToneSlotAssignment slots)
    {
        var seen = new List<string>();
        string Once(string slot)
        {
            if (string.IsNullOrWhiteSpace(slot)) return slot;
            if (seen.Any(s => ToneKeyEdits.Same(s, slot))) return "";
            seen.Add(slot);
            return slot;
        }

        return slots with { ToneA = Once(slots.ToneA), ToneB = Once(slots.ToneB), ToneC = Once(slots.ToneC), ToneD = Once(slots.ToneD) };
    }

    // The changes that switch to the tone already playing once from is to, and did not before the swap (D25).
    private static List<ToneChange> Redundant(Arrangement arrangement, string newBase, string from, string to)
    {
        var dropped = new List<ToneChange>();
        string? playingBefore = arrangement.ToneBase, playingAfter = newBase;
        foreach (var change in ToneChangeStepPlan.Ordered(arrangement))
        {
            var after = ToneKeyEdits.Same(change.ToneName, from) ? to : change.ToneName;
            var wasRedundant = ToneKeyEdits.Same(change.ToneName, playingBefore);
            playingBefore = change.ToneName;
            if (ToneKeyEdits.Same(after, playingAfter) && !wasRedundant)
            {
                dropped.Add(change);
                continue;
            }

            playingAfter = after;
        }

        return dropped;
    }
}
