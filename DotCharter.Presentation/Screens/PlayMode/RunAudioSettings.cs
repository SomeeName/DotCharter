// What one Play Mode run asks of the audio and the highway; a drop shift is applied only below zero, a transpose of 0 means none (see RunPitch).

using DotCharter.Core.Domain.Project;

namespace DotCharter.Presentation.Screens.PlayMode;

public sealed record RunAudioSettings(
    RunPitch Pitch,
    double PlaybackSpeed,
    double ScrollSpeed,
    bool Metronome,
    bool Claps,
    bool MuteMyInstrument,
    Arrangement? Arrangement);
