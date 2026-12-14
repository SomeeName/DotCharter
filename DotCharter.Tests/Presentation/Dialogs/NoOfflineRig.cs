using DotCharter.Services.Ai.Match;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;

namespace DotCharter.Tests.Presentation.Dialogs;

/// <summary>An offline rig that is not there, as on a machine without the native engine: the Tone designer's sound card says so.</summary>
internal sealed class NoOfflineRig : IOfflineRigHost
{
    public static readonly NoOfflineRig Instance = new();

    public bool IsAvailable => false;

    public string Describe() => "no offline rig (test)";

    public void Render(DcRigPreset rig, float[] left, float[] right, int sampleRate) => throw new InvalidOperationException("no offline rig");

    public void Dispose()
    {
    }
}
