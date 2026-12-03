using DotCharter.Services.Ai.Generate;
using DotCharter.Services.Editing.Tones;
using DotCharter.Services.State;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>A checked tone proposal: what it is about, what changes, and the edit for the project it was checked against.</summary>
internal sealed record ToneProposalPlan(string Subject, IReadOnlyList<ToneProposalChange> Changes, IChartAction Action);

/// <summary>
///     Checks a tone proposal against a project and builds its edit. The same code runs when the proposal arrives (on a
///     copy) and again when the charter applies it (on the live project), so whatever made it wrong since then is found
///     before anything is written.
/// </summary>
internal static class ToneProposalPlanner
{
    /// <summary>The longest display name of a tone.</summary>
    public const int MaxNameLength = 64;

    public static ToneProposalPlan? Plan(ChartProject project, Arrangement? arrangement, ChartProposalKind kind,
        ToneProposalRequest request, RsGearCatalog catalog, out ChartProposalRejection? rejection)
    {
        if (request.Name is { } name && (name.Length is 0 or > MaxNameLength || name.Any(char.IsControl) || name != name.Trim()))
            return No(out rejection, ChartProposalRejectionCodes.NameInvalid, $"\"{name}\" is not a usable tone name");
        if (kind == ChartProposalKind.ToneSlots) return Slots(project, arrangement!, request.Slots!, out rejection);
        if (kind == ChartProposalKind.ToneCreate) return Create(project, request, catalog, out rejection);

        if (Find(project, request.Key) is not { } tone)
        {
            return No(out rejection, ChartProposalRejectionCodes.UnknownTone,
                $"the project has no tone with the key \"{request.Key}\"; see get_tones");
        }

        if (ToneRevisions.Of(tone) != request.Revision)
        {
            return No(out rejection, ChartProposalRejectionCodes.StaleRevision,
                $"the tone \"{tone.Key}\" changed since it was read; read it again");
        }

        return kind switch
        {
            ChartProposalKind.ToneEdit => Edit(project, tone, request, catalog, out rejection),
            ChartProposalKind.ToneRename => Rename(project, tone, request.NewKey!, out rejection),
            _ => Delete(project, tone, out rejection)
        };
    }

    private static ToneProposalPlan? Create(ChartProject project, ToneProposalRequest request, RsGearCatalog catalog,
        out ChartProposalRejection? rejection)
    {
        if (Find(project, request.Key) is { } taken) return Taken(out rejection, taken.Key);
        var missing = new[] { "Amp", "Cabinet" }.FirstOrDefault(s => !request.Gear!.Any(g => g.Slot == s && g.Gear is not null));
        if (missing is not null)
            return No(out rejection, ChartProposalRejectionCodes.SlotRequired, $"a new tone needs gear in the {missing} slot");

        var gear = new ToneGearPlan(catalog);
        rejection = gear.Add(request.Gear!, _ => null) ?? gear.Check(request.VolumeDb, request.Descriptors);
        if (rejection is not null) return null;
        var tone = gear.Build(request.Key, request.Name!, request.VolumeDb!.Value, request.Descriptors!);
        if (RsToneCatalogValidation.FirstFault(tone, catalog) is { } fault) return No(out rejection, fault.Code, fault.Message);

        var definition = new ToneDefinition { Key = tone.Key, Name = tone.Name, Json = RsToneJsonWriter.Write(tone) };
        var names = ToneGearSlotNames.All.Select(slot => gear.Slots.FirstOrDefault(s => s.Name == slot)?.Gear?.Name).OfType<string>();
        return new ToneProposalPlan(tone.Key, [new ToneProposalChange(ToneChangeKind.Created, After: string.Join(", ", names))],
            new UpsertToneDefinitionAction(project, null, definition));
    }

    private static ToneProposalPlan? Edit(ChartProject project, ToneDefinition tone, ToneProposalRequest request, RsGearCatalog catalog,
        out ChartProposalRejection? rejection)
    {
        if (ToneBodyEdit.Open(tone.Json) is not { } body)
        {
            return No(out rejection, ChartProposalRejectionCodes.ToneUnreadable,
                $"the body of \"{tone.Key}\" is not a tone DotCharter can edit");
        }

        var gear = new ToneGearPlan(catalog);
        rejection = gear.Add(request.Gear ?? [], body.GearIn) ?? gear.Check(request.VolumeDb, request.Descriptors);
        if (rejection is not null) return null;
        if (request.Name is { } name)
        {
            if (!string.Equals(name, tone.Name, StringComparison.Ordinal) && ToneUses.ByName(project, tone))
            {
                return No(out rejection, ChartProposalRejectionCodes.ToneInUse,
                    $"the chart uses this tone by its display name \"{tone.Name}\", so the name stays: {ToneUses.Describe(ToneUses.Of(project, tone))}");
            }

            body.SetName(tone.Name, name);
        }

        if (request.VolumeDb is { } volume) body.SetVolume(volume);
        if (request.Descriptors is { } descriptors) body.SetDescriptors(descriptors);
        foreach (var slot in gear.Slots) body.SetSlot(slot, catalog);
        if (body.Changes.Count == 0) return NoChange(out rejection);
        var edited = new ToneDefinition { Key = tone.Key, Name = request.Name ?? tone.Name, Json = body.ToJson() };
        return new ToneProposalPlan(tone.Key, body.Changes, new UpsertToneDefinitionAction(project, tone.Key, edited));
    }

    private static ToneProposalPlan? Rename(ChartProject project, ToneDefinition tone, string newKey, out ChartProposalRejection? rejection)
    {
        rejection = null;
        var plan = ToneKeyEdits.PlanRename(project, tone.Key, newKey);
        // The rename trims its input; a proposal is refused, never repaired.
        if (plan.Outcome == ToneKeyRenameOutcome.InvalidKey || newKey != plan.NewKey)
        {
            return No(out rejection, RsToneFaultCodes.BadKey, $"\"{newKey}\" is not a tone key (a letter, then letters, digits or " +
                $"underscores, at most {RsToneAuthoring.MaxKeyLength} characters)");
        }

        if (plan.Outcome == ToneKeyRenameOutcome.Taken) return Taken(out rejection, newKey);
        if (!plan.IsReady) return NoChange(out rejection);
        var changes = new List<ToneProposalChange> { new(ToneChangeKind.Key, "", tone.Key, newKey) };
        var uses = ToneUses.Of(project, tone).Count(u => ToneKeyEdits.Same(u.Reference, tone.Key));
        if (uses > 0) changes.Add(new ToneProposalChange(ToneChangeKind.Uses, Count: uses));
        return new ToneProposalPlan(tone.Key, changes, plan.Action!);
    }

    private static ToneProposalPlan? Delete(ChartProject project, ToneDefinition tone, out ChartProposalRejection? rejection)
    {
        rejection = null;
        var uses = ToneUses.Of(project, tone);
        if (uses.Count > 0)
        {
            return No(out rejection, ChartProposalRejectionCodes.ToneInUse,
                $"the tone \"{tone.Key}\" is in use: {ToneUses.Describe(uses)}");
        }

        return new ToneProposalPlan(tone.Key, [new ToneProposalChange(ToneChangeKind.Deleted)],
            new UpsertToneDefinitionAction(project, tone.Key, null));
    }

    private static ToneProposalPlan? Slots(ChartProject project, Arrangement arrangement, ToneSlotsProposal slots,
        out ChartProposalRejection? rejection)
    {
        rejection = null;
        if (arrangement.ArrangementType == ArrangementType.Vocal)
        {
            return No(out rejection, ChartProposalRejectionCodes.UnknownArrangement,
                $"\"{arrangement.Name}\" is a vocal arrangement and has no tone slots");
        }

        var unknown = new[] { slots.Base, slots.A, slots.B, slots.C, slots.D }.FirstOrDefault(key =>
            !string.IsNullOrEmpty(key) && !project.ToneDefinitions.Any(d => string.Equals(d.Key, key, StringComparison.Ordinal)));
        if (unknown is not null)
            return No(out rejection, ChartProposalRejectionCodes.UnknownTone, $"the project has no tone with the key \"{unknown}\"; see get_tones");

        var before = ToneSlotAssignment.Capture(arrangement);
        var after = ToneSlotsEdit.Apply(before, slots);
        var changes = ToneSlotsEdit.Changes(before, after);
        if (changes.Count == 0) return NoChange(out rejection);
        var switched = new[] { after.ToneA, after.ToneB, after.ToneC, after.ToneD }.Where(k => k.Length > 0).ToList();
        if (switched.Distinct(StringComparer.OrdinalIgnoreCase).Count() != switched.Count)
            return No(out rejection, ChartProposalRejectionCodes.Duplicate, "two of the slots A to D would hold the same tone");
        if (ToneSlotsEdit.CutOff(arrangement, after) is { } cutOff)
        {
            return No(out rejection, ChartProposalRejectionCodes.TooManyTones,
                $"the tone changes to \"{cutOff}\" would have no slot left; an arrangement has four (A to D)");
        }

        return new ToneProposalPlan(arrangement.Name, changes, new AssignArrangementTonesAction(arrangement, before, after));
    }

    private static ToneDefinition? Find(ChartProject project, string key) =>
        project.ToneDefinitions.FirstOrDefault(d => ToneKeyEdits.Same(d.Key, key));

    private static ToneProposalPlan? Taken(out ChartProposalRejection? rejection, string key) =>
        No(out rejection, ChartProposalRejectionCodes.ToneExists, $"the project already has a tone with the key \"{key}\"");

    private static ToneProposalPlan? NoChange(out ChartProposalRejection? rejection) =>
        No(out rejection, ChartProposalRejectionCodes.NoChange, "the proposal changes nothing");

    private static ToneProposalPlan? No(out ChartProposalRejection? rejection, string code, string reason)
    {
        rejection = new ChartProposalRejection(code, reason);
        return null;
    }
}
