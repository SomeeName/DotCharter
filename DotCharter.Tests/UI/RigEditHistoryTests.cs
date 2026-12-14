using System.ComponentModel;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.UI.Logic;
using DotCharter.Tone.UI.ViewModels.PlayMode;

namespace DotCharter.Tests.UI;

/// <summary>
///     The rig's undo history on its own (#1760): which card edits count, how a
///     burst becomes one step, and that putting a step back never records itself.
///     No chain, no board: the live rig is a field the test edits.
/// </summary>
public sealed class RigEditHistoryTests
{
    private DcRigPreset _live = Rig(0.1f);
    private long _now;
    private readonly List<DcRigPreset> _applied = [];
    private int _changed;

    private static DcRigPreset Rig(float drive) =>
        new([new DcRigModule("drive", new Dictionary<string, float> { ["gain"] = drive })]);

    private static float GainOf(DcRigPreset rig) => rig.Modules.Single().Params["gain"];

    private RigEditHistory NewHistory()
    {
        RigEditHistory? history = null;
        history = new RigEditHistory(() => _live, state =>
        {
            Assert.True(history!.IsApplying, "a history step is applied with recording off");
            history.NoteEdit(); // the board's own rebuild notes an edit: it must not count
            _applied.Add(state);
            _live = state;
        }, () => _changed++)
        {
            Clock = () => _now,
        };
        history.Reset();
        return history;
    }

    [Fact]
    public void A_burst_of_edits_is_one_undo_step_and_a_pause_starts_the_next()
    {
        var history = NewHistory();

        _live = Rig(0.2f);
        history.NoteEdit();
        _now += 100;
        _live = Rig(0.3f);
        history.NoteEdit();
        _now += RigHistory<DcRigPreset>.BurstGapMs + 1;
        _live = Rig(0.4f);
        history.NoteEdit();

        Assert.True(history.Undo());
        Assert.Equal(0.3f, GainOf(_live));
        Assert.True(history.Undo());
        Assert.Equal(0.1f, GainOf(_live));
        Assert.False(history.CanUndo);
        Assert.True(history.Redo());
        Assert.Equal(0.3f, GainOf(_live));
    }

    [Fact]
    public void Undo_with_nothing_to_undo_applies_nothing()
    {
        var history = NewHistory();

        Assert.False(history.Undo());
        Assert.False(history.Redo());
        Assert.Empty(_applied);
    }

    [Fact]
    public void Edits_made_while_applying_quietly_are_not_recorded()
    {
        var history = NewHistory();

        history.ApplyQuietly(() =>
        {
            _live = Rig(0.9f);
            history.NoteEdit();
        });

        Assert.False(history.IsApplying);
        Assert.False(history.CanUndo);
    }

    [Fact]
    public void An_undo_leaves_redo_available_and_does_not_record_itself()
    {
        var history = NewHistory();
        _live = Rig(0.5f);
        history.NoteEdit();

        Assert.True(history.Undo());

        Assert.Single(_applied);
        Assert.False(history.CanUndo);
        Assert.True(history.CanRedo);
    }

    [Fact]
    public void A_committed_gesture_is_its_own_step_even_inside_a_burst()
    {
        var history = NewHistory();
        _live = Rig(0.2f);
        history.NoteEdit();
        _live = Rig(0.3f);
        history.Commit();

        Assert.True(history.Undo());
        Assert.Equal(0.2f, GainOf(_live));
    }

    [Fact]
    public void Tracked_cards_note_bypass_sidechain_and_value_edits_only()
    {
        var history = NewHistory();
        var card = new Notifier();
        var value = new Notifier();
        history.Track(card, [value]);
        var before = _changed;

        card.Raise("IsSelected");
        value.Raise("DisplayText");
        Assert.Equal(before, _changed);

        _live = Rig(0.2f);
        card.Raise(nameof(PedalNodeViewModel.Bypassed));
        _now += RigHistory<DcRigPreset>.BurstGapMs + 1;
        _live = Rig(0.3f);
        card.Raise(nameof(PedalNodeViewModel.SidechainSource));
        _now += RigHistory<DcRigPreset>.BurstGapMs + 1;
        _live = Rig(0.4f);
        value.Raise(nameof(PedalParamViewModel.Value));

        Assert.Equal(before + 3, _changed);
        Assert.True(history.Undo());
        Assert.True(history.Undo());
        Assert.True(history.Undo());
        Assert.Equal(0.1f, GainOf(_live));
    }

    [Fact]
    public void Reset_forgets_every_step()
    {
        var history = NewHistory();
        _live = Rig(0.2f);
        history.NoteEdit();

        history.Reset();

        Assert.False(history.CanUndo);
        Assert.False(history.CanRedo);
    }

    private sealed class Notifier : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
