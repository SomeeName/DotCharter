// The rig header's A/B compare: the two slots, the SWITCH / A / B / seed verbs and the lamp state. Split out of PedalboardViewModel.

using CommunityToolkit.Mvvm.Input;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.UI.Logic;

namespace DotCharter.Tone.UI.ViewModels.PlayMode;

/// <summary>
///     The A/B compare over <see cref="ToneCompareSlots" />.
/// </summary>
/// <param name="level">Level-matched switching over the same slots (built by the board).</param>
/// <param name="applyToSeat">Applies a slot's rig to the SELECTED SEAT verbatim.</param>
/// <param name="sync">Re-mirrors the board after a slot was applied.</param>
internal sealed class RigCompareSwitch(
    Func<RigCompareLevelViewModel> level,
    Action<DcRigPreset> applyToSeat,
    Action sync)
{
    private string _label = "A";

    public ToneCompareSlots Slots { get; } = new();

    /// <summary>The lamps (and maybe the label) changed.</summary>
    public event Action? StateChanged;

    /// <summary>The live compare slot, as a letter for the button face.</summary>
    public string Label
    {
        get => _label;
        set
        {
            _label = value;
            RaiseState();
        }
    }

    /// <summary>Which of the two compare slots is live — the header draws A and
    /// B as a lit pair rather than one button that renames itself.</summary>
    public bool IsSlotA => Slots.Active == ToneCompareSlot.A;

    private RelayCommand? _toggle;
    private RelayCommand<string?>? _select;
    private RelayCommand? _seed;

    /// <summary>
    ///     Swaps the live rig for the other compare slot (the header's SWITCH),
    ///     storing what is playing into the slot being left. That store is the
    ///     whole design: without it a knob moved on A is discarded the moment you
    ///     flip to B and back, which is exactly when a player is least likely to
    ///     notice they lost it.
    ///     <para>
    ///         <b>Never gated.</b> It must not sit behind <c>CanCompare</c>, which
    ///         is false on every freshly opened rig — so the first press
    ///         of a button labelled SWITCH would do nothing at all. The empty case is
    ///         a FORK now (<see cref="ToneCompareSlots.SelectSlot" />): the other
    ///         slot starts as a copy of what is playing, so the press always
    ///         lands somewhere and nothing audible is lost.
    ///     </para>
    /// </summary>
    public RelayCommand ToggleCommand => _toggle ??= new(Toggle);

    /// <summary>
    ///     Goes straight to slot A or B — the header's A/B pair, which is not drawn as
    ///     two lit <c>Border</c>s (those could not be clicked
    ///     at all). They are the primary control (every amp sim's is), so they are
    ///     buttons over the same rule SWITCH uses. The parameter is "A" or "B",
    ///     from the segment's CommandParameter.
    /// </summary>
    public RelayCommand<string?> SelectSlotCommand => _select ??= new(SelectSlot);

    /// <summary>Copies the current sound into both slots — "start comparing from
    /// here". Change something afterwards and SWITCH toggles between the change
    /// and this.</summary>
    public RelayCommand SeedCommand => _seed ??= new(Seed);

    public void Toggle() => Apply(Slots.Toggle(level().Snapshot()));

    public void SelectSlot(string? slot)
    {
        if (!Enum.TryParse<ToneCompareSlot>(slot, ignoreCase: true, out var wanted)) return;
        Apply(Slots.SelectSlot(wanted, level().Snapshot()));
    }

    /// <summary>
    ///     Pushes the rig a slot change handed back, then republishes the lamp
    ///     state. A null rig means the model decided the chain must not be
    ///     touched (already on that slot, or a fork that changed no sound) — the
    ///     lamps still move, because <see cref="ToneCompareSlots.Active" /> did.
    ///     <para>
    ///         <b>It applies to the SELECTED SEAT, not seat 0.</b> Every seat has
    ///         its own chain (ABI v28) and the rig's seat picker
    ///         repoints <c>_dsp</c>, so a plain <c>Apply</c> here compared player
    ///         1's tone while player 2's board was on screen — the wrong-guitar
    ///         shape — the same flaw as a tuner reading the global tap.
    ///     </para>
    ///     <para>
    ///         Applied as a USER-origin preset on purpose — the factory path
    ///         loudness-normalizes, and a comparison whose two sides are silently
    ///         re-levelled is not a comparison. A compare slot is a snapshot of
    ///         what was heard and must come back verbatim.
    ///     </para>
    /// </summary>
    private void Apply(DcRigPreset? incoming)
    {
        if (incoming is not null)
        {
            var compareLevel = level();
            incoming = compareLevel.Prepare(incoming, out var trim);
            applyToSeat(incoming);
            compareLevel.SetLiveTrim(trim);
            sync();
        }

        Label = Slots.Active == ToneCompareSlot.A ? "A" : "B";
    }

    public void Seed()
    {
        Slots.SeedFrom(level().Snapshot());
        level().Forget();
        Label = "A";
    }

    /// <summary>Empties both compare slots — the board they were snapshots OF is
    /// not the board on screen (a seat repoint or a profile switch). Called
    /// from <c>ResyncAll</c>; without it, SWITCH applied the previous seat's whole
    /// rig onto the seat now selected.</summary>
    public void Reset()
    {
        Slots.Reset();
        level().Forget();
        Label = "A";
    }

    /// <summary>Raised on every set, not only on a change: a seed that lands back
    /// on the slot already live changes no label, and the lamps must still be told
    /// the truth about a strip the player just pressed.</summary>
    private void RaiseState() => StateChanged?.Invoke();
}
