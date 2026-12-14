// The rig's SCENES (A–H): switch, rename, store and clear over the chain's managed
// scene set, the switch that waits for a tone still arriving, and the scene bar's
// lamps. Pure: the board is reached through IRigSceneHost, so it is testable
// without a chain service, a preset browser or a view.

using DotCharter.Tone.Audio.Dsp;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Dsp.Scenes;

namespace DotCharter.Tone.UI.Logic;

/// <summary>What the scene logic needs from the board that hosts it.</summary>
internal interface IRigSceneHost
{
    /// <summary>The chain of the seat on screen (the seat picker repoints it).</summary>
    IDspChainService Chain { get; }

    /// <summary>The live rig, with its scenes.</summary>
    DcRigPreset BuildCurrentRig();

    /// <summary>A tone is being diffed onto the chain right now.</summary>
    bool IsToneArriving { get; }

    /// <summary>Counts tone applies, so a deferred switch lands only on the tone it waited for.</summary>
    long ToneApplyGeneration { get; }

    /// <summary>A scene is a sound to hear: turns the master bypass off.</summary>
    void EnsureMasterBypassOff();

    /// <summary>Puts a scene's rig on the seat on screen verbatim, and re-reads the board.</summary>
    void ApplySceneRig(DcRigPreset rig);

    /// <summary>Redraws one button of the scene bar.</summary>
    void ShowSceneSlot(int index, string? name, bool stored, bool active);

    /// <summary><see cref="RigSceneController.ActiveIndex" /> changed.</summary>
    void ActiveSceneChanged();
}

internal sealed class RigSceneController
{
    private readonly IRigSceneHost _host;
    private readonly RigEditHistory _history;
    private (long Generation, int Scene)? _sceneAfterApply;

    public RigSceneController(IRigSceneHost host, RigEditHistory history)
    {
        _host = host;
        _history = history;
    }

    /// <summary>The scene that is playing (0..7). A rig without scenes plays A.</summary>
    public int ActiveIndex { get; private set; }

    /// <summary>A switch is waiting for the tone that is arriving.</summary>
    public bool HasDeferredSwitch => _sceneAfterApply is not null;

    /// <summary>
    ///     Switches to scene <paramref name="index" /> (0..7 = A..H) — the bar's
    ///     buttons, keys 1–8 and the scene MIDI CC all land here.
    ///     <para>
    ///         <b>It never adds or removes a unit.</b> The target rig is the LIVE
    ///         rig with the scene's params and bypass written over it
    ///         (<see cref="RigScenes.Switch" />), so the applier's diff reuses
    ///         every node and writes values only: delay and reverb tails ring on
    ///         through the switch, and it is as fast as turning the knobs. The
    ///         scene being left needs no store — the live values ARE the active
    ///         scene (<see cref="DcRigSnapshot.FromChain" /> folds them in), which
    ///         is Helix's "snapshot edits: recall": an edit is never lost by
    ///         switching away.
    ///     </para>
    ///     <para>
    ///         An unused scene is FORKED from what is playing (the rule the A/B
    ///         compare uses), so the press always lands somewhere and nothing
    ///         audible changes. One switch is one undo step. A switch turns the
    ///         master bypass off first: a scene is a sound to hear.
    ///     </para>
    /// </summary>
    public void Select(int index)
    {
        if (index is < 0 or >= RigSceneSet.Count) return;

        // A TONE IS ARRIVING (the apply queue is diffing it onto the chain on a
        // worker): the chain is half one rig and half the other, and a switch
        // built from that snapshot would put the half-old rig back once the apply
        // lets go of the chain. A pedal board sends exactly this — a program
        // change and the scene CC together — so the switch waits for the tone
        // and lands on IT (OnPresetApplied → ApplyDeferred).
        if (_host.IsToneArriving)
        {
            _sceneAfterApply = (_host.ToneApplyGeneration, index);
            return;
        }

        Switch(index);
    }

    /// <summary>The scene a switch asked for while a tone was arriving, now that it has.</summary>
    public void ApplyDeferred()
    {
        if (_sceneAfterApply is not { } request) return;
        _sceneAfterApply = null;
        if (request.Generation == _host.ToneApplyGeneration) Switch(request.Scene);
    }

    /// <summary>Drops a waiting switch: the tone failed, or the board it was asked
    /// for went away.</summary>
    public void CancelDeferred() => _sceneAfterApply = null;

    private void Switch(int index)
    {
        _host.EnsureMasterBypassOff();

        var live = _host.BuildCurrentRig();
        var next = RigScenes.Switch(live, index);
        if (next is null)
        {
            Refresh();
            return;
        }

        _history.ApplyQuietly(() =>
        {
            if (ReferenceEquals(next.Modules, live.Modules))
            {
                // a fork: the sound does not change, only the scene set does
                _host.Chain.Scenes = next.Scenes;
            }
            else
            {
                // verbatim (USER origin, never re-levelled), onto the seat on screen
                _host.ApplySceneRig(next);
            }
        });

        Refresh();
        _history.Commit();
    }

    /// <summary>Names scene <paramref name="index" /> (blank = back to its letter).</summary>
    public void Rename(int index, string? name)
    {
        if (index is < 0 or >= RigSceneSet.Count) return;
        var live = _host.BuildCurrentRig();
        var set = live.Scenes ?? RigScenes.Start(live.Modules);
        Commit(RigScenes.Rename(set, index, name));
    }

    /// <summary>Stores what is playing into scene <paramref name="index" />
    /// ("store current sound here"). The playing scene already IS the live rig.</summary>
    public void Store(int index)
    {
        if (index is < 0 or >= RigSceneSet.Count) return;
        var live = _host.BuildCurrentRig();
        var set = live.Scenes ?? RigScenes.Start(live.Modules);
        if (set.Active == index) return;
        Commit(RigScenes.Store(set, index, live.Modules));
    }

    /// <summary>Empties scene <paramref name="index" /> (never the one playing).</summary>
    public void Clear(int index)
    {
        var live = _host.BuildCurrentRig();
        if (live.Scenes is not { } set || set.Active == index) return;
        Commit(RigScenes.Clear(set, index));
    }

    /// <summary>Puts an edited scene set on the chain (a set that says nothing
    /// beyond the live rig is no scenes at all) as one undo step.</summary>
    private void Commit(RigSceneSet set)
    {
        _host.Chain.Scenes = RigScenes.IsTrivial(set) ? null : set;
        Refresh();
        _history.Commit();
    }

    /// <summary>Re-reads the scene bar from the chain. Called after every board
    /// reconcile (a preset apply, an undo, an engine rebuild, a seat or profile
    /// switch) because each of them can bring a different scene set.</summary>
    public void Refresh()
    {
        var set = _host.Chain.Scenes is { } scenes ? RigScenes.Normalize(scenes) : null;
        var active = set?.Active ?? 0;
        for (var i = 0; i < RigSceneSet.Count; i++)
        {
            var slot = set?.Slots[i];
            _host.ShowSceneSlot(i, slot?.Name, i == active || slot?.IsStored == true, i == active);
        }

        if (ActiveIndex == active) return;
        ActiveIndex = active;
        _host.ActiveSceneChanged();
    }
}
