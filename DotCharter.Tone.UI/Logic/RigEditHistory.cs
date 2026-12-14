// The rig's UNDO / REDO over whole-rig snapshots: which card edits count as a step,
// how a burst of them (one knob drag) becomes one step, a discrete gesture as a step
// of its own, and the guard that stops an undo, a redo or a scene switch from
// recording itself as a new edit. Pure: the board hands in how to snapshot and how
// to apply a rig, so it is testable without a chain or a view.

using System.ComponentModel;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.UI.ViewModels.PlayMode;

namespace DotCharter.Tone.UI.Logic;

internal sealed class RigEditHistory
{
    private readonly RigHistory<DcRigPreset> _history = new(RigEditState.IsSameState);
    private readonly Func<DcRigPreset> _snapshot;
    private readonly Action<DcRigPreset> _apply;
    private readonly Action _changed;

    /// <param name="snapshot">The live rig as it is now (with its scenes).</param>
    /// <param name="apply">Puts a rig from the history back on the board, verbatim.</param>
    /// <param name="changed">Undo / redo availability may have changed.</param>
    public RigEditHistory(Func<DcRigPreset> snapshot, Action<DcRigPreset> apply, Action changed)
    {
        _snapshot = snapshot;
        _apply = apply;
        _changed = changed;
    }

    /// <summary>The clock bursts are coalesced by (ms). Tests replace it.</summary>
    public Func<long> Clock { get; set; } = () => Environment.TickCount64;

    public bool CanUndo => _history.CanUndo;
    public bool CanRedo => _history.CanRedo;

    /// <summary>A history step, a scene switch or the like is being put on the
    /// board: the edits it causes are not the player's and are not recorded.</summary>
    public bool IsApplying { get; private set; }

    /// <summary>Wires a card's edits into the history: its bypass and sidechain
    /// source (<paramref name="card" />) and every param and string value
    /// (<paramref name="values" />).</summary>
    public void Track(INotifyPropertyChanged card, IEnumerable<INotifyPropertyChanged> values)
    {
        card.PropertyChanged += OnCardEdited;
        foreach (var value in values) value.PropertyChanged += OnValueEdited;
    }

    private void OnCardEdited(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PedalNodeViewModel.Bypassed) or nameof(PedalNodeViewModel.SidechainSource)) NoteEdit();
    }

    private void OnValueEdited(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PedalParamViewModel.Value)) NoteEdit();
    }

    /// <summary>Something about the rig changed: a step for undo (one per burst).</summary>
    public void NoteEdit()
    {
        if (IsApplying) return;
        _history.Edited(_snapshot(), Clock());
        _changed();
    }

    /// <summary>A discrete gesture (a scene switched, renamed, stored or cleared):
    /// always one undo step of its own.</summary>
    public void Commit()
    {
        _history.Committed(_snapshot());
        _changed();
    }

    /// <summary>Starts the history over — the board on screen is a different one
    /// (a seat or profile switch, an engine rebuild).</summary>
    public void Reset()
    {
        _history.Reset(_snapshot());
        _changed();
    }

    /// <summary>Runs <paramref name="apply" /> with recording switched off.</summary>
    public void ApplyQuietly(Action apply)
    {
        IsApplying = true;
        try
        {
            apply();
        }
        finally
        {
            IsApplying = false;
        }
    }

    /// <summary>The rig as it was before the last edit. False when there is none.</summary>
    public bool Undo() => Restore(_history.Undo(_snapshot()));

    /// <summary>The edit undo took back. False when there is none.</summary>
    public bool Redo() => Restore(_history.Redo(_snapshot()));

    private bool Restore(DcRigPreset? state)
    {
        if (state is null) return false;
        ApplyQuietly(() => _apply(state));
        return true;
    }
}
