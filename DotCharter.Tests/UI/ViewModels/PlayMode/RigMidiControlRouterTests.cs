using DotCharter.Tone.Audio.Midi;
using DotCharter.Tone.UI.ViewModels.PlayMode;

namespace DotCharter.Tests.UI.ViewModels.PlayMode;

/// <summary>What a controller's CC and program change do on the rig,
/// over a recording target: no board, no MIDI device, no Avalonia.</summary>
public sealed class RigMidiControlRouterTests
{
    private sealed class Target : IRigMidiTarget
    {
        public RigMidiRouting Routing { get; set; } = RigMidiRouting.Default;
        public bool IsLearning { get; set; }
        public bool SetlistTakes { get; set; }
        public int OwnToneCount { get; set; } = 2;
        public List<string> Calls { get; } = [];

        public void SelectScene(int index) => Calls.Add($"scene {index}");
        public void DriveAssignments(int channel, int controller, int value) => Calls.Add($"cc {controller}={value}");

        public bool SelectSetlistProgram(int program)
        {
            Calls.Add($"setlist {program}");
            return SetlistTakes;
        }

        public void ApplyOwnTone(int index) => Calls.Add($"tone {index}");
    }

    [Fact]
    public void TheSceneCc_SelectsAScene_AndAnOutOfRangeValueDoesNothing()
    {
        var target = new Target();
        var router = new RigMidiControlRouter(target);
        var sceneCc = RigMidiRouting.DefaultSceneCc;

        router.HandleControl(0, sceneCc, 2);
        router.HandleControl(0, sceneCc, 127);

        Assert.Equal(["scene 2"], target.Calls);
    }

    [Fact]
    public void AnyOtherCc_AndTheSceneCcDuringALearn_DriveTheAssignments()
    {
        var target = new Target();
        var router = new RigMidiControlRouter(target);
        var sceneCc = RigMidiRouting.DefaultSceneCc;

        router.HandleControl(0, sceneCc + 1, 5);
        target.IsLearning = true;
        router.HandleControl(0, sceneCc, 3);

        Assert.Equal([$"cc {sceneCc + 1}=5", $"cc {sceneCc}=3"], target.Calls);
    }

    [Fact]
    public void AProgram_GoesToTheSetlistFirst_ThenToTheOwnTones_NeverWrapping()
    {
        var target = new Target();
        var router = new RigMidiControlRouter(target);

        router.HandleProgram(0, 1);
        router.HandleProgram(0, 2); // only two own tones: ignored, not wrapped
        target.SetlistTakes = true;
        router.HandleProgram(0, 0);

        Assert.Equal(["setlist 1", "tone 1", "setlist 2", "setlist 0"], target.Calls);
    }
}
