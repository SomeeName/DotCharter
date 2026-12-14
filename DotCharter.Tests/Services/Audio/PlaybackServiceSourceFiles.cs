namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     The source files the service's lints must read: every
///     <c>JuceAudioPlaybackService*.cs</c> partial (derived, so a new partial is
///     covered the day it appears) PLUS the collaborators extracted from them.
///     An extracted class is no longer a partial, so a lint that globbed
///     only the partials would stop seeing the moved code and pass vacuously —
///     that is why every such lint reads this list instead of its own glob.
/// </summary>
internal static class PlaybackServiceSourceFiles
{
    /// <summary>Repo-relative paths of the collaborators lifted out of the partials.
    /// Add a file here in the same change that moves code out of the service.
    /// <c>EngineRebuildStateReplayTests</c> fails when a Tone/Services file writes engine state and is missing here.</summary>
    public static readonly string[] Collaborators =
    [
        "DotCharter.Tone/Audio/AudioDeviceProbeBuilder.cs",
        "DotCharter.Tone/Audio/AudioDeviceWatchdog.cs",
        "DotCharter.Tone/Audio/ChartSynth/ChartSynthEngineDriver.cs",
        "DotCharter.Tone/Audio/ChartSynth/IChartSynthBackend.cs",
        "DotCharter.Tone/Audio/ClickLevels.cs",
        "DotCharter.Tone/Audio/Diagnostics/AudioHealthMonitor.cs",
        "DotCharter.Tone/Audio/Engine/AudioDeviceCatalog.cs",
        "DotCharter.Tone/Audio/Engine/AudioEngineHost.cs",
        "DotCharter.Tone/Audio/Engine/AudioWaveformGeneration.cs",
        "DotCharter.Tone/Audio/Engine/DeviceRateRequests.cs",
        "DotCharter.Tone/Audio/Engine/EngineConfigPolicy.cs",
        "DotCharter.Tone/Audio/Engine/EngineStateReplay.cs",
        "DotCharter.Tone/Audio/Engine/LiveInputRouting.cs",
        "DotCharter.Tone/Audio/Engine/MasterMediaPlayer.cs",
        "DotCharter.Tone/Audio/Engine/MasterBusMixer.cs",
        "DotCharter.Tone/Audio/Engine/MasterBusOutputs.cs",
        "DotCharter.Tone/Audio/Engine/MediaRebuildReplay.cs",
        "DotCharter.Tone/Audio/Engine/MediaRebuildRecovery.cs",
        "DotCharter.Tone/Audio/Engine/MediaSourceOwnership.cs",
        "DotCharter.Tone/Audio/Engine/MediaSourceSwap.cs",
        "DotCharter.Tone/Audio/Engine/PlayheadReadback.cs",
        "DotCharter.Tone/Audio/Engine/StemPlayer.cs",
        "DotCharter.Tone/Audio/Engine/TransportClock.cs",
        "DotCharter.Tone/Audio/Engine/WasapiDeviceLabels.cs",
        "DotCharter.Tone/Audio/Equalizer/MasterBusEq.cs",
        "DotCharter.Tone/Audio/ExternalInsert/ExternalProcessInserts.cs",
        "DotCharter.Tone/Audio/Midi/ChartMidiPlayback.cs",
        "DotCharter.Tone/Audio/Midi/ChartMidiPreview.cs",
        "DotCharter.Tone/Audio/Midi/ChartMidiRoute.cs",
        "DotCharter.Tone/Audio/Midi/RigMidiInput.cs",
        "DotCharter.Tone/Audio/Reamp/ReampTakes.cs",
        "DotCharter.Tone/Audio/Vst/GuitarVstChain.cs",
        "DotCharter.Tone/Audio/Vst/PluginHost.cs",
        "DotCharter.Tone/Audio/Vst/Sandbox/VstSandboxHosting.cs",
        "DotCharter.Tone/Audio/Vst/Sandbox/VstSandboxChainEdit.cs",
        "DotCharter.Tone/Audio/Vst/Sandbox/VstSandboxLoadRejections.cs",
        "DotCharter.Tone/Audio/Vst/Sandbox/VstSandboxShutdown.cs",
        "DotCharter.Tone/Audio/Vst/Sandbox/VstSandboxSeat.cs",
        "DotCharter.Tone/Audio/Vst/Sandbox/VstSandboxRecovery.cs",
        "DotCharter.Tone/Audio/Vst/VstRebuildState.cs",
        "DotCharter.Tone/Audio/Vst/VstInputOrder.cs",
        "DotCharter.Tone/Audio/Vst/VstChainWork.cs",
        "DotCharter.Tone/Audio/Vst/VstPluginFacts.cs",
        "DotCharter.Tone/Audio/Vst/VstPluginScanner.cs",
    ];

    /// <summary>Absolute paths, partials then collaborators, each group in ordinal order.
    /// Fails when a listed collaborator is gone, so the list cannot rot silently.</summary>
    public static string[] All()
    {
        var root = TestPaths.RepoRoot();
        var partials = Directory.GetFiles(Path.Combine(root, "DotCharter.Tone", "Audio"), "JuceAudioPlaybackService*.cs")
            .OrderBy(p => p, StringComparer.Ordinal);
        var collaborators = Collaborators.Select(rel => Path.Combine(root, rel)).ToArray();
        foreach (var path in collaborators)
            Assert.True(File.Exists(path), $"{path} is listed as a JuceAudioPlaybackService collaborator but is gone; update PlaybackServiceSourceFiles.");
        return [.. partials, .. collaborators];
    }
}
