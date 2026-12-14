// What a MIDI controller's CC and program change do on the rig: scene select, knob assignments, setlist / own-tone programs. Split out of PedalboardViewModel.

using DotCharter.Tone.Audio.Midi;

namespace DotCharter.Tone.UI.ViewModels.PlayMode;

/// <summary>What <see cref="RigMidiControlRouter" /> drives on the rig it serves.</summary>
internal interface IRigMidiTarget
{
    /// <summary>What a program change and the scene CC do right now.</summary>
    RigMidiRouting Routing { get; }

    /// <summary>A MIDI learn is in progress on the macro bank.</summary>
    bool IsLearning { get; }

    void SelectScene(int index);

    /// <summary>A CC for the knob assignments (and a learn in progress).</summary>
    void DriveAssignments(int channel, int controller, int value);

    /// <summary>Program n of the active setlist; false when no setlist took it.</summary>
    bool SelectSetlistProgram(int program);

    /// <summary>How many of the player's own tones (My Tones) there are.</summary>
    int OwnToneCount { get; }

    void ApplyOwnTone(int index);
}

/// <summary>Routes controller messages, on the UI thread, onto the rig.</summary>
internal sealed class RigMidiControlRouter(IRigMidiTarget target)
{
    /// <summary>
    ///     A CC from the controller, on the UI thread. The SCENE CC (69 by
    ///     default, value 0..7 = A..H) selects a scene; every other CC drives the
    ///     knob assignments. A MIDI learn in progress takes the next CC whatever
    ///     it is — the player is pointing a pedal at a knob.
    /// </summary>
    public void HandleControl(int channel, int controller, int value)
    {
        if (!target.IsLearning && target.Routing.IsSceneSelect(channel, controller))
        {
            if (RigMidiRouting.SceneFor(value) is { } scene) target.SelectScene(scene);
            return;
        }

        target.DriveAssignments(channel, controller, value);
    }

    /// <summary>
    ///     A PROGRAM CHANGE, on the UI thread: program n is entry n of the active
    ///     setlist (0 = the first); with no setlist active, the n-th of the
    ///     player's own tones (My Tones, in their order). A program with nothing
    ///     behind it is ignored, never wrapped onto another tone.
    /// </summary>
    public void HandleProgram(int channel, int program)
    {
        if (!target.Routing.AcceptsProgram(channel)) return;
        if (target.SelectSetlistProgram(program)) return;
        if (program >= 0 && program < target.OwnToneCount) target.ApplyOwnTone(program);
    }
}
