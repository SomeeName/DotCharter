// Moving gear between slots: by drag and drop or the keyboard, knob values included, as one edit.
using CommunityToolkit.Mvvm.ComponentModel;
using DotCharter.Presentation.Contracts.Dialogs;

namespace DotCharter.Presentation.Screens.Dialogs;

public sealed partial class ToneEditorViewModel
{
    [ObservableProperty][NotifyPropertyChangedFor(nameof(HasGearMoveNote))] private string _gearMoveNote = "";

    public bool HasGearMoveNote => GearMoveNote.Length > 0;

    /// <summary>Both slots must accept what they would end up with: a filled target swaps.</summary>
    public bool CanMoveGear(IToneGearSlot from, IToneGearSlot to) =>
        from is ToneGearSlot { HasGear: true } source && to is ToneGearSlot target && !ReferenceEquals(source, target)
        && target.Options.Contains(source.SelectedOption) && source.Options.Contains(target.SelectedOption);

    public bool MoveGear(IToneGearSlot from, IToneGearSlot to)
    {
        if (from is not ToneGearSlot { HasGear: true } source || to is not ToneGearSlot target || ReferenceEquals(source, target)) return false;
        if (!CanMoveGear(source, target))
        {
            GearMoveNote = _loc.Format("Dialog_Tones_GearRefused", source.GearDisplayName, target.Label);
            return false;
        }

        source.SwapWith(target);
        SelectedGearSlot = target;
        GearMoveNote = "";
        MarkChanged(true);
        return true;
    }

    public bool MoveGearBy(IToneGearSlot from, int direction)
    {
        if (from is not ToneGearSlot { HasGear: true } source) return false;
        for (var i = GearSlots.ToList().IndexOf(source) + direction; i >= 0 && i < GearSlots.Count; i += direction)
        {
            if (CanMoveGear(source, GearSlots[i])) return MoveGear(source, GearSlots[i]);
        }

        GearMoveNote = _loc.Format(direction > 0 ? "Dialog_Tones_GearNoSlotBelow" : "Dialog_Tones_GearNoSlotAbove", source.GearDisplayName);
        return false;
    }

    partial void OnSelectedGearSlotChanged(ToneGearSlot? value) => GearMoveNote = "";
}
