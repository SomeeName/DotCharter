using DotCharter.Tone.Audio.Dsp;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Dsp.Scenes;
using DotCharter.Tone.UI.Logic;

namespace DotCharter.Tests.UI;

/// <summary>
///     The scene logic on its own (#1760), over a fake host: a switch that waits
///     for an arriving tone, a fork that changes no sound, a stored scene applied
///     verbatim with recording off, and the bar's lamps. The board-level journeys
///     stay in <see cref="RigScenesTests" />.
/// </summary>
public sealed class RigSceneControllerTests
{
    private static DcRigModule Drive(float gain) => new("drive", new Dictionary<string, float> { ["gain"] = gain });

    private static (RigSceneController Scenes, Host Host, RigEditHistory History) NewScenes(float gain = 0.1f)
    {
        var host = new Host { Modules = [Drive(gain)] };
        var history = new RigEditHistory(host.BuildCurrentRig, host.ApplySceneRig, () => { });
        history.Reset();
        host.History = history;
        var scenes = new RigSceneController(host, history);
        host.Scenes = scenes;
        return (scenes, host, history);
    }

    [Fact]
    public void An_unused_scene_forks_from_what_is_playing_without_touching_the_sound()
    {
        var (scenes, host, history) = NewScenes();

        scenes.Select(2);

        Assert.Empty(host.Applied);
        Assert.Equal(2, host.Chain.Scenes?.Active);
        Assert.Equal(2, scenes.ActiveIndex);
        Assert.Equal(1, host.ActiveChanges);
        Assert.True(history.CanUndo);
        Assert.Equal(new[] { false, false, true }, host.Slots[..3].Select(s => s.Active));
    }

    [Fact]
    public void A_stored_scene_is_applied_verbatim_with_recording_off_and_is_one_undo_step()
    {
        var (scenes, host, history) = NewScenes(0.1f);
        scenes.Select(1); // B forked from 0.1
        host.Modules = [Drive(0.7f)]; // B's knob turned: the live rig IS scene B
        history.NoteEdit();
        scenes.Select(0);

        Assert.Single(host.Applied);
        Assert.True(host.AppliedWhileQuiet.Single());
        Assert.Equal(0.1f, host.Modules.Single().Params["gain"]);
        Assert.Equal(0, scenes.ActiveIndex);
        Assert.True(history.Undo());
        Assert.Equal(0.7f, host.Modules.Single().Params["gain"]);
    }

    [Fact]
    public void A_switch_asked_for_while_a_tone_arrives_lands_on_that_tone_only()
    {
        var (scenes, host, _) = NewScenes();
        host.IsToneArriving = true;

        scenes.Select(3);

        Assert.True(scenes.HasDeferredSwitch);
        Assert.Null(host.Chain.Scenes);

        host.IsToneArriving = false;
        host.ToneApplyGeneration++;
        scenes.ApplyDeferred();
        Assert.Null(host.Chain.Scenes); // a newer tone than the one it waited for

        host.IsToneArriving = true;
        scenes.Select(3);
        host.IsToneArriving = false;
        scenes.ApplyDeferred();
        Assert.Equal(3, scenes.ActiveIndex);
        Assert.False(scenes.HasDeferredSwitch);
    }

    [Fact]
    public void A_cancelled_switch_never_lands()
    {
        var (scenes, host, _) = NewScenes();
        host.IsToneArriving = true;
        scenes.Select(4);
        host.IsToneArriving = false;

        scenes.CancelDeferred();
        scenes.ApplyDeferred();

        Assert.Equal(0, scenes.ActiveIndex);
    }

    [Fact]
    public void A_switch_turns_the_master_bypass_off_first()
    {
        var (scenes, host, _) = NewScenes();

        scenes.Select(1);

        Assert.Equal(1, host.BypassOffCalls);
    }

    [Fact]
    public void Rename_store_and_clear_edit_the_set_and_light_the_bar()
    {
        var (scenes, host, history) = NewScenes();

        scenes.Rename(5, "Solo");
        Assert.Equal("Solo", host.Slots[5].Name);
        Assert.True(history.CanUndo);

        scenes.Store(6);
        Assert.True(host.Slots[6].Stored);

        scenes.Clear(6);
        Assert.False(host.Slots[6].Stored);

        scenes.Store(0); // the scene playing already is the live rig
        scenes.Clear(0); // and is never emptied
        Assert.True(host.Slots[0].Stored);
        Assert.Equal(0, scenes.ActiveIndex);
    }

    [Fact]
    public void A_set_that_says_nothing_beyond_the_live_rig_is_no_scenes_at_all()
    {
        var (scenes, host, _) = NewScenes();
        scenes.Store(2);

        scenes.Clear(2);

        Assert.Null(host.Chain.Scenes);
    }

    [Fact]
    public void Refresh_draws_all_eight_buttons_from_the_chain()
    {
        var (scenes, host, _) = NewScenes();
        host.Chain.Scenes = RigScenes.Start(host.Modules) with { Active = 0 };

        scenes.Refresh();

        Assert.Equal(RigSceneSet.Count, host.Slots.Count(s => s.Drawn));
        Assert.True(host.Slots[0].Active);
        Assert.True(host.Slots[0].Stored);
        Assert.All(host.Slots[1..], s => Assert.False(s.Stored));
    }

    private sealed class Host : IRigSceneHost
    {
        public readonly FakeDspChainService Fake = new();
        public IReadOnlyList<DcRigModule> Modules = [];
        public readonly List<DcRigPreset> Applied = [];
        public readonly List<bool> AppliedWhileQuiet = [];
        public readonly (string? Name, bool Stored, bool Active, bool Drawn)[] Slots =
            new (string?, bool, bool, bool)[RigSceneSet.Count];

        public RigEditHistory? History;
        public RigSceneController? Scenes;
        public int ActiveChanges;
        public int BypassOffCalls;

        public IDspChainService Chain => Fake;
        public bool IsToneArriving { get; set; }
        public long ToneApplyGeneration { get; set; }

        public DcRigPreset BuildCurrentRig() => new(Modules) { Scenes = RigScenes.Fold(Fake.Scenes, Modules) };

        public void EnsureMasterBypassOff() => BypassOffCalls++;

        public void ApplySceneRig(DcRigPreset rig)
        {
            Applied.Add(rig);
            AppliedWhileQuiet.Add(History?.IsApplying == true);
            Modules = rig.Modules;
            Fake.Scenes = rig.Scenes;
        }

        public void ShowSceneSlot(int index, string? name, bool stored, bool active) =>
            Slots[index] = (name, stored, active, true);

        public void ActiveSceneChanged() => ActiveChanges++;
    }
}
