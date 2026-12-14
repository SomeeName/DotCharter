using DotCharter.Services.Editing.Proposals;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.UI.ViewModels.Editor.Inspector;

/// <summary>What a tone proposal changes, in the UI language: "Tube Screamer Drive: 40 → 55". Gear names are the catalogue's.</summary>
internal static class ToneProposalText
{
    /// <summary>How many changes the row itself spells out; the rest are counted, and the tooltip has them all.</summary>
    public const int ShownInRow = 3;

    public static string Short(IReadOnlyList<ToneProposalChange> changes, ILocalizationService localization)
    {
        var lines = changes.Take(ShownInRow).Select(c => Line(c, localization)).ToList();
        if (changes.Count > ShownInRow)
            lines.Add(localization.Plural("Proposals_Tone_MoreOne", "Proposals_Tone_More", changes.Count - ShownInRow));
        return string.Join(" · ", lines);
    }

    public static string Full(IReadOnlyList<ToneProposalChange> changes, ILocalizationService localization) =>
        string.Join(Environment.NewLine, changes.Select(c => Line(c, localization)));

    private static string Line(ToneProposalChange c, ILocalizationService localization) => c.Kind switch
    {
        ToneChangeKind.Created => localization.Format("Proposals_Tone_New", c.After),
        ToneChangeKind.Deleted => c.Before.Length > 0 ? localization.Format("Proposals_Tone_DeleteNamed", c.Before) : localization["Proposals_Tone_Delete"],
        ToneChangeKind.Uses => localization.Plural("Proposals_Tone_UseOne", "Proposals_Tone_Uses", c.Count),
        ToneChangeKind.Volume => Pair(localization["Dialog_Tones_Volume"], c.Before + " dB", c.After + " dB", localization),
        ToneChangeKind.Key => Pair(localization["Dialog_Tones_Key"], c.Before, c.After, localization),
        ToneChangeKind.Name => Pair(localization["Dialog_Tones_Name"], c.Before, c.After, localization),
        ToneChangeKind.Descriptors => Pair(localization["Dialog_Tones_Descriptors"], c.Before, c.After, localization),
        ToneChangeKind.Gear => Pair(GearSlot(c.Subject, localization), c.Before, c.After, localization),
        ToneChangeKind.Slot => Pair(ToneSlot(c.Subject, localization), c.Before, c.After, localization),
        _ => Pair(c.Subject, c.Before, c.After, localization)
    };

    private static string Pair(string what, string before, string after, ILocalizationService localization)
    {
        var empty = localization["Dialog_Tones_GearNone"];
        return $"{what}: {(before.Length == 0 ? empty : before)} → {(after.Length == 0 ? empty : after)}";
    }

    /// <summary>The row's label: the default tone, or the arrangement's ticked tones.</summary>
    private static string ToneSlot(string subject, ILocalizationService localization) => subject switch
    {
        "Base" => localization["Dialog_Tones_ToneBase"],
        "Tones" => localization["Dialog_Tones_ArrangementsSection"],   // ToneSlotsEdit.TonesSubject
        _ => subject
    };

    private static string GearSlot(string slot, ILocalizationService localization)
    {
        if (!ToneGearSlotNames.TryParse(slot, out var role, out var index)) return slot;
        return role switch
        {
            RsGearRole.Amp => localization["Dialog_Tones_SlotAmp"],
            RsGearRole.Cabinet => localization["Dialog_Tones_SlotCabinet"],
            RsGearRole.PrePedal => localization.Format("Dialog_Tones_SlotPre", index),
            RsGearRole.Rack => localization.Format("Dialog_Tones_SlotRack", index),
            _ => localization.Format("Dialog_Tones_SlotLoop", index)
        };
    }
}
