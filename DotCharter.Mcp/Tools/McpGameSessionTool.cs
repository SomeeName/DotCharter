using System.Globalization;
using DotCharter.Tone.Audio.Tonelab;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     <c>start_game_session</c> and <c>end_game_session</c>: the in-game tone session the Tone Designer's "Preview
///     in: Rocksmith" starts, for an AI app. Start attaches to a running game or starts it through the same launcher (its
///     mirror, its build check, its failure reasons, in the designer's words) and waits until it is ready; it starts only
///     the game, never DotCharter. End quits a game DotCharter started and lets go of one the user started.
/// </summary>
internal sealed class McpGameSessionTool(Func<IGameToneSession?>? session)
{
    /// <summary>How long a start waits for the game when the call names no limit.</summary>
    public const double DefaultWaitSeconds = 120;

    /// <summary>The longest wait.</summary>
    public const double MaxWaitSeconds = 300;

    private static readonly McpEnglishText English = new();

    public async Task<object> StartAsync(StartGameSessionArgs a)
    {
        var wait = a.WaitSeconds ?? DefaultWaitSeconds;
        if (wait is < 0 or > MaxWaitSeconds) throw new McpToolException($"waitSeconds must be from 0 to {MaxWaitSeconds}");
        var status = await Require().StartAsync(TimeSpan.FromSeconds(wait), CancellationToken.None);
        if (!status.IsReady && status.State != TonelabSessionState.Starting) throw new McpToolException($"the game is not ready: {Reason(status)}");
        return Answer(status);
    }

    public async Task<object> EndAsync() => Answer(await Require().EndAsync(CancellationToken.None));

    private IGameToneSession Require() => session?.Invoke() ?? throw new McpToolException("this build cannot reach the game");

    private static object Answer(GameSessionStatus status) => new
    {
        state = status.State.ToString().ToLowerInvariant(),
        ready = status.IsReady,
        reason = status.IsReady ? null : Reason(status),
        note = status.IsReady
            ? "The game is ready: measure_game_tone plays tones through it. end_game_session ends it again."
            : status.State == TonelabSessionState.Starting ? "The game is still starting; call start_game_session again to keep waiting." : null
    };

    /// <summary>Why the game is not ready, in the Tone Designer's words (English).</summary>
    internal static string Reason(GameSessionStatus status) =>
        status.IsReady ? ""
        : status.State == TonelabSessionState.Starting ? StartingReason(status)
        : status.VersionRefusal is { } old
            ? string.Format(CultureInfo.InvariantCulture, English["Dialog_Tones_InGameVersion"], old.Detail, "v" + TonelabProtocol.Version)
        : GameToneLaunchFailureText.ResourceKey(status.Failure) is { } failed ? English[failed]
        : status.CanLaunch ? English["Dialog_Tones_InGameNotRunning"]
        : English["Dialog_Tones_InGameNotConnected"];

    private static string StartingReason(GameSessionStatus status) => status.LaunchAttempt > 1
        ? string.Format(CultureInfo.InvariantCulture, English[status.Restarting ? "Dialog_Tones_InGameStartingAgain" : "Dialog_Tones_InGameStartingRetry"],
            status.LaunchAttempt, status.MaxLaunchAttempts)
        : English["Dialog_Tones_InGameStarting"];
}

internal sealed record StartGameSessionArgs(double? WaitSeconds = null);
