namespace DotCharter.Tone.Audio.Tonelab;

/// <summary>
///     Starts Rocksmith with tonelab injected (or injects into the running game). The public
///     implementation is <see cref="TonelabGameLauncher" />, registered only when the install
///     carries <c>tools/tonelab/</c> (docs/agents/services/tonelab-bridge.md § Lifecycle).
///     Without one, the designer asks the user to start the game with tonelab and press Reconnect.
/// </summary>
public interface IGameToneLauncher
{
    /// <summary>The running launch once tonelab is injected, or null when it failed (the reason is logged by the implementation).</summary>
    Task<IGameToneLaunch?> LaunchAsync(CancellationToken ct);

    /// <summary>Why the last <see cref="LaunchAsync" /> returned null; <see cref="GameToneLaunchFailure.None" /> after a launch that worked.</summary>
    GameToneLaunchFailure LastFailure => GameToneLaunchFailure.None;
}

/// <summary>Why a launch failed, for the reason the UI prints.</summary>
public enum GameToneLaunchFailure
{
    None,

    /// <summary>The direct start needs the Steam client running; it is not.</summary>
    SteamNotRunning,

    /// <summary>The tone-server folder could not be brought up to date (the log names the file).</summary>
    MirrorFailed,

    /// <summary>RS_ASIO.ini of the live folder could not be prepared (or the game started meanwhile).</summary>
    IniRefused,

    /// <summary>The game did not start, or no process showed up.</summary>
    StartFailed,

    /// <summary>The helper could not inject tonelab into the game.</summary>
    InjectFailed,

    /// <summary>The game ran but tonelab never reported ready within the bounded wait.</summary>
    StartTimedOut,

    /// <summary>The game closed during its boot again after the one start DotCharter tries again by itself.</summary>
    ExitedDuringStart,

    /// <summary>The game closed or crashed while a session was attached to it (not through DotCharter's quit).</summary>
    GameExited,

    /// <summary>The exe is not a build tonelab knows (or its header could not be read); nothing was started or injected.</summary>
    UnknownGameBuild
}

/// <summary>The text the Tone Designer and the toolbar show for each failed start, as resx keys.</summary>
public static class GameToneLaunchFailureText
{
    /// <summary>The resx key that says why the last start failed and what to do; null for <see cref="GameToneLaunchFailure.None" />.</summary>
    public static string? ResourceKey(GameToneLaunchFailure failure) => failure switch
    {
        GameToneLaunchFailure.None => null,
        GameToneLaunchFailure.SteamNotRunning => "Dialog_Tones_InGameSteamNotRunning",
        GameToneLaunchFailure.MirrorFailed => "Dialog_Tones_InGameMirrorFailed",
        GameToneLaunchFailure.IniRefused => "Dialog_Tones_InGameIniRefused",
        GameToneLaunchFailure.InjectFailed => "Dialog_Tones_InGameInjectFailed",
        GameToneLaunchFailure.StartTimedOut => "Dialog_Tones_InGameStartTimedOut",
        GameToneLaunchFailure.ExitedDuringStart => "Dialog_Tones_InGameExitedDuringStart",
        GameToneLaunchFailure.GameExited => "Dialog_Tones_InGameGameExited",
        GameToneLaunchFailure.UnknownGameBuild => "Dialog_Tones_InGameUnknownBuild",
        _ => "Dialog_Tones_InGameLaunchFailed"
    };
}

/// <summary>One launch: the game's pid, who started it, and how it ends.</summary>
public interface IGameToneLaunch
{
    int ProcessId { get; }

    /// <summary>True when the game runs with the driverless RS_ASIO.ini (or without RS ASIO): it opens NO ASIO device, so DotCharter keeps its own.</summary>
    bool GameOpensNoAudioDevice { get; }

    /// <summary>True when DotCharter started the game, so DotCharter ends it; false for a game the user started, which is only ever detached.</summary>
    bool StartedByApp { get; }

    /// <summary>tonelab's <c>tonelab.log</c> for a game DotCharter started: the session waits for its ready line before touching the pipe. Null for a game DotCharter did not start.</summary>
    string? BootLogPath => null;

    /// <summary>True when the game runs from its live folder (Steam's start), so RS_ASIO.ini was swapped around it and it must end with the app.</summary>
    bool UsesLiveGameFolder => false;

    /// <summary>
    ///     Ends a game DotCharter started: <paramref name="sendQuit" /> (the pipe's <c>quit</c>), a few
    ///     seconds for the game to exit, only then the process is ended, and RS_ASIO.ini is put back.
    ///     For a game the user started this does nothing at all.
    /// </summary>
    Task EndAsync(Func<CancellationToken, Task<bool>> sendQuit, CancellationToken ct);
}
