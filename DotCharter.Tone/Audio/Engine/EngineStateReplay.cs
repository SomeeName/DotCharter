using JuceSharp;

namespace DotCharter.Tone.Audio.Engine;

/// <summary>
///     One piece of engine state that is not part of <c>JuceEngineConfig</c>, so a fresh engine starts
///     without it. <see cref="AudioEngineHost" /> replays every registered one onto each new engine, in
///     registration order; <paramref name="Name" /> is what the log names when that one write fails.
/// </summary>
internal sealed record EngineStateReplay(string Name, Action<JuceAudioEngine> ReplayOnto);
