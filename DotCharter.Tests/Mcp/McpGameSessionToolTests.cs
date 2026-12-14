using DotCharter.Tone.Audio.Tonelab;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     <c>start_game_session</c> and <c>end_game_session</c> over a real MCP client: the start runs the session's own
///     probe and launch (the Tone Designer's), answers ready, says why in the designer's words when the start failed, and
///     the end quits the session. The session is a fake; nothing starts a game.
/// </summary>
public sealed class McpGameSessionToolTests
{
    [Fact]
    public async Task Start_launches_the_game_when_none_runs_and_answers_ready()
    {
        var session = new FakeTonelabSession { State = TonelabSessionState.Disconnected, CanLaunch = true, LaunchTo = TonelabSessionState.Ready };
        await using var rig = await McpTestRig.StartAsync(gameSession: new TonelabGameSessionControl(session));

        var answer = await rig.ReadAsync("start_game_session", new { waitSeconds = 0 });

        Assert.True(answer.GetProperty("ready").GetBoolean());
        Assert.Equal("ready", answer.GetProperty("state").GetString());
        Assert.Equal(1, session.Launches);
    }

    [Fact]
    public async Task A_running_game_is_attached_and_not_started_again()
    {
        var session = new FakeTonelabSession { State = TonelabSessionState.Disconnected, CanLaunch = true, ProbeTo = TonelabSessionState.Ready };
        await using var rig = await McpTestRig.StartAsync(gameSession: new TonelabGameSessionControl(session));

        var answer = await rig.ReadAsync("start_game_session", new { waitSeconds = 0 });

        Assert.True(answer.GetProperty("ready").GetBoolean());
        Assert.Equal(0, session.Launches);
    }

    [Fact]
    public async Task A_failed_start_is_refused_with_the_designers_reason()
    {
        var session = new FakeTonelabSession
        {
            State = TonelabSessionState.Disconnected, CanLaunch = true, LastLaunchFailure = GameToneLaunchFailure.SteamNotRunning
        };
        await using var rig = await McpTestRig.StartAsync(gameSession: new TonelabGameSessionControl(session));
        await using var bare = await McpTestRig.StartAsync();

        var (text, isError) = await rig.CallAsync("start_game_session", new { waitSeconds = 0 });
        var (none, noneIsError) = await bare.CallAsync("start_game_session", new { waitSeconds = 0 });

        Assert.True(isError && noneIsError);
        Assert.Contains("Steam is not running", text, StringComparison.Ordinal);
        Assert.Contains("cannot reach the game", none, StringComparison.Ordinal);
        Assert.Equal(1, session.Launches);
    }

    [Fact]
    public async Task End_quits_the_session()
    {
        var session = new FakeTonelabSession { State = TonelabSessionState.Ready, CanLaunch = true };
        await using var rig = await McpTestRig.StartAsync(gameSession: new TonelabGameSessionControl(session));

        await rig.ReadAsync("end_game_session");

        Assert.Equal(1, session.Quits);
    }
}
