namespace DotCharter.Services.Export.Rocksmith;

/// <summary>
///     The tone slots a package build uses when no tone-map override exists, shared by the SNG and RS-XML writers and
///     the export validator so all of them agree. <see cref="Resolve" /> asks <see cref="ToneSlotPlanner" />; the Tone
///     Designer still shows <see cref="Declared" />, the A to D the arrangement carries as an order hint.
/// </summary>
public static class RsToneSlots
{
    /// <summary>
    ///     The base tone and the first four planned slots (Tone_A..Tone_D) from <see cref="ToneSlotPlanner" />: the part
    ///     the RS XML, RSCP and SNG writers can hold today. Slot ids are the SNG tone-event ids.
    /// </summary>
    public static (string ToneBase, string[] Slots) Resolve(Arrangement arrangement)
    {
        var plan = ToneSlotPlanner.Plan(arrangement);
        return (plan.Base, [.. plan.ClassicSlots]);
    }

    /// <summary>
    ///     The base tone and every planned slot, Tone_A up to Tone_Z, for the package writers: the manifest, the .hsan
    ///     header and the SNG. Index i is slot letter i and the SNG tone-event id i (0 = A, 25 = Z). The first four are
    ///     the same as <see cref="Resolve" />, so a chart with five tones or fewer builds exactly what it did before;
    ///     the rest only switch with the Extended Range mod.
    /// </summary>
    public static (string ToneBase, string[] Slots) ResolveAll(Arrangement arrangement)
    {
        var plan = ToneSlotPlanner.Plan(arrangement);
        return (plan.Base, [.. plan.Slots]);
    }

    /// <summary>
    ///     The slots and base the arrangement itself DECLARES, without the tone-change names a build
    ///     would put into the free slots. This is what the Tone designer shows: the Issues tab (D01)
    ///     reads the declared slots, so a slot filled only at build time must not look declared.
    /// </summary>
    public static (string ToneBase, string[] Slots) Declared(Arrangement arrangement) => Build(arrangement);

    private static (string ToneBase, string[] Slots) Build(Arrangement arrangement)
    {
        var slots = new List<string>(4);
        foreach (var configured in new[]
                 {
                     arrangement.ToneA, arrangement.ToneB, arrangement.ToneC, arrangement.ToneD
                 })
        {
            if (!string.IsNullOrWhiteSpace(configured) && !slots.Contains(configured))
                slots.Add(configured);
        }

        var toneBase = !string.IsNullOrWhiteSpace(arrangement.ToneBase)
            ? arrangement.ToneBase
            : !string.IsNullOrWhiteSpace(arrangement.StartingTone)
                ? arrangement.StartingTone
                : slots.FirstOrDefault() ?? "";

        return (toneBase, slots.ToArray());
    }
}
