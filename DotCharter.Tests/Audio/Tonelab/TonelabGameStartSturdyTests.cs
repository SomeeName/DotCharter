using DotCharter.Tone.Audio.Tonelab;

namespace DotCharter.Tests.Audio.Tonelab;

/// <summary>
///     #1233, the game side of the Rocksmith preview: the hidden frame cap follows the preview, a boot that exits is logged and
///     started once more, a running start is not started twice, and a game that closes mid-session says so. Fake launchers and
///     fake exits only; nothing is launched.
/// </summary>
public sealed class TonelabGameStartSturdyTests : IDisposable
{
    private const string LogPath = @"C:\fake\tonelab.log";
    private const string Tone = """{ "GearList": { "Amp": { "Key": "Amp_A" } }, "Key": "t" }""";

    private readonly CancellationTokenSource _deadline = TonelabSessionTests.Bounded(TonelabSessionTests.CaseDeadline);

    private CancellationToken Ct => _deadline.Token;

    public void Dispose() => _deadline.Dispose();

    [Fact]
    public async Task TheFrameCap_GoesUpBeforeTheFirstTone_OncePerGame_AndBackAfterTheRestore()
    {
        using var game = new TonelabGameMock();
        using var session = new TonelabSession(() => [game.ProcessId], null, null, TonelabSessionTests.Quick, time: TonelabSessionTests.ReplyClock)
        {
            DrivesFrameCap = true
        };
        var tone = game.TonePath;
        await File.WriteAllTextAsync(tone, Tone, Ct);
        await session.ProbeAsync(Ct);

        Assert.True((await session.ApplyToneFileAsync(tone, Ct)).IsOk);
        Assert.True((await session.ApplyToneFileAsync(tone, Ct)).IsOk);
        Assert.True((await session.RestoreToneAsync(Ct)).IsOk);
        Assert.True((await session.ApplyToneFileAsync(tone, Ct)).IsOk);

        Assert.Equal(
        [
            "status", "perf hidden_fps 60", "tone apply-file " + tone, "tone apply-file " + tone, "tone restore", "perf hidden_fps 10",
            "perf hidden_fps 60", "tone apply-file " + tone
        ], game.Commands());
    }

    /// <summary>The app's session drives the cap; the protocol tests' sessions (internal constructor) pin exact command lists without it.</summary>
    [Fact]
    public void TheAppsSession_DrivesTheFrameCap()
    {
        var source = File.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "DotCharter.Tone", "Audio", "Tonelab", "TonelabSession.cs"));
        var appConstructor = source[source.IndexOf("public TonelabSession(IAppLogger logger", StringComparison.Ordinal)..];
        Assert.Contains("DrivesFrameCap = true;", appConstructor[..appConstructor.IndexOf('}')], StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheFrameCap_IsSentAgainToANewGame_AndARefusedFirstToneTakesItBack()
    {
        using var first = new TonelabGameMock();
        using var second = new TonelabGameMock();
        second.UnknownGear.Add("Amp_A");
        var pids = new List<int> { first.ProcessId };
        using var session = new TonelabSession(() => pids, null, null, TonelabSessionTests.Quick, time: TonelabSessionTests.ReplyClock)
        {
            DrivesFrameCap = true
        };
        var tone = first.TonePath;
        await File.WriteAllTextAsync(tone, Tone, Ct);
        await session.ProbeAsync(Ct);
        Assert.True((await session.ApplyToneFileAsync(tone, Ct)).IsOk);

        pids[0] = second.ProcessId;
        await session.ReconnectAsync(Ct);
        Assert.False((await session.ApplyToneFileAsync(tone, Ct)).IsOk);

        Assert.Equal(["status", "perf hidden_fps 60", "tone apply-file " + tone, "perf hidden_fps 10"], second.Commands());
    }

    [Fact]
    public async Task ABootThatExits_CopiesTheEndOfTonelabsLog_ThenStartsOnceMoreByItself()
    {
        using var crashed = new TonelabGameMock { Status = "starting v1" };
        using var good = new TonelabGameMock();
        var logger = new FakeAppLogger();
        var log = $"[ 0.0] tonelab M2 loaded into pid {crashed.ProcessId}\n[ 1.0] boot: native sign-in trigger armed\n[ 2.0] boot: last words\n";
        var exits = new ExitSwitch();
        var launcher = new Launcher([crashed.ProcessId, good.ProcessId]);
        var warningsAtSecondLaunch = -1;
        launcher.OnLaunch = pid =>
        {
            if (pid != good.ProcessId) return;
            warningsAtSecondLaunch = logger.Entries.Count(e => e.Message.Contains("exited during its boot", StringComparison.Ordinal));
            log += $"[ 0.1] tonelab M2 loaded into pid {pid}\n[ 9.0] ready: profile loaded\n";
        };
        using var session = Session(launcher, () => log, exits, logger);

        Assert.Equal(TonelabSessionState.Starting, await session.LaunchAsync(Ct));
        var firstWatch = session.ExitWatch;
        exits.Exit(crashed.ProcessId);
        await firstWatch.WaitAsync(Ct);
        await AwaitReadyPoll(session);

        Assert.Equal(["launch", "launch"], launcher.Calls);
        Assert.Equal(1, warningsAtSecondLaunch);
        var copied = Assert.Single(logger.Entries, e => e.Message.Contains("exited during its boot", StringComparison.Ordinal));
        Assert.Contains("exit code -1073741819", copied.Message, StringComparison.Ordinal);
        Assert.Contains("boot: last words", copied.Message, StringComparison.Ordinal);
        Assert.Equal(TonelabSessionState.Ready, session.State);
        Assert.Equal(good.ProcessId, session.ProcessId);
        Assert.Equal(2, session.LaunchAttempt);
        Assert.True(session.RestartingAfterExit);
        Assert.Empty(crashed.Commands());
    }

    [Fact]
    public async Task ASecondExitDuringTheBoot_GivesUpWithItsOwnReason()
    {
        using var first = new TonelabGameMock { Status = "starting v1" };
        using var second = new TonelabGameMock { Status = "starting v1" };
        var log = $"[ 0.0] tonelab M2 loaded into pid {first.ProcessId}\n";
        var exits = new ExitSwitch();
        var launcher = new Launcher([first.ProcessId, second.ProcessId, 999_999])
        {
            OnLaunch = pid => log += $"[ 0.0] tonelab M2 loaded into pid {pid}\n"
        };
        using var session = Session(launcher, () => log, exits, new FakeAppLogger());

        await session.LaunchAsync(Ct);
        var watch = session.ExitWatch;
        exits.Exit(first.ProcessId);
        await watch.WaitAsync(Ct);
        watch = session.ExitWatch;
        exits.Exit(second.ProcessId);
        await watch.WaitAsync(Ct);

        Assert.Equal(["launch", "launch"], launcher.Calls);
        Assert.Equal(TonelabSessionState.Disconnected, session.State);
        Assert.Equal(GameToneLaunchFailure.ExitedDuringStart, session.LastLaunchFailure);
        Assert.Equal("Dialog_Tones_InGameExitedDuringStart", GameToneLaunchFailureText.ResourceKey(session.LastLaunchFailure));
    }

    [Fact]
    public async Task AGameDotCharterQuitDuringItsBoot_IsNotStartedAgain()
    {
        using var game = new TonelabGameMock { Status = "starting v1" };
        var log = $"[ 0.0] tonelab M2 loaded into pid {game.ProcessId}\n";
        var exits = new ExitSwitch();
        var launcher = new Launcher([game.ProcessId, 999_999]);
        using var session = Session(launcher, () => log, exits, new FakeAppLogger());

        await session.LaunchAsync(Ct);
        var watch = session.ExitWatch;
        await session.QuitAsync(Ct);
        exits.Exit(game.ProcessId);
        await watch.WaitAsync(Ct);

        Assert.Equal(["launch"], launcher.Calls);
        Assert.Equal(GameToneLaunchFailure.None, session.LastLaunchFailure);
    }

    [Fact]
    public async Task ASecondStart_WhileOneRuns_OrWhileTheGameBoots_DoesNothingExtra()
    {
        using var game = new TonelabGameMock { Status = "starting v1" };
        var log = $"[ 0.0] tonelab M2 loaded into pid {game.ProcessId}\n";
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var launcher = new Launcher([game.ProcessId, 999_999]) { Hold = hold.Task };
        using var session = Session(launcher, () => log, new ExitSwitch(), new FakeAppLogger());

        var first = session.LaunchAsync(Ct);
        var second = session.LaunchAsync(Ct);
        Assert.Same(first, second);
        hold.SetResult();
        Assert.Equal(TonelabSessionState.Starting, await first.WaitAsync(Ct));

        Assert.Equal(TonelabSessionState.Starting, await session.LaunchAsync(Ct));
        Assert.Equal(["launch"], launcher.Calls);
        Assert.Equal(1, session.LaunchAttempt);
        await session.QuitAsync(Ct);
    }

    [Fact]
    public async Task AGameThatClosesMidSession_SaysSo_AndStartWorksAgain()
    {
        using var game = new TonelabGameMock();
        var exits = new ExitSwitch();
        var launcher = new Launcher([game.ProcessId, game.ProcessId]) { BootLog = null };
        using var session = Session(launcher, () => null, exits, new FakeAppLogger());

        Assert.Equal(TonelabSessionState.Ready, await session.LaunchAsync(Ct));
        Assert.Equal(TonelabSessionState.Ready, await session.LaunchAsync(Ct));
        Assert.Equal(["launch"], launcher.Calls);

        var watch = session.ExitWatch;
        exits.Exit(game.ProcessId);
        await watch.WaitAsync(Ct);
        Assert.Equal(TonelabSessionState.Disconnected, session.State);
        Assert.Equal("Dialog_Tones_InGameGameExited", GameToneLaunchFailureText.ResourceKey(session.LastLaunchFailure));

        exits.Reset(game.ProcessId);
        Assert.Equal(TonelabSessionState.Ready, await session.LaunchAsync(Ct));
        Assert.Equal(["launch", "launch"], launcher.Calls);
        Assert.Equal(GameToneLaunchFailure.None, session.LastLaunchFailure);
    }

    [Fact]
    public void KeepGameRunningOnExit_ReadsTheSetting_AndTheAppWiresItToTheConfig()
    {
        var keep = false;
        using var session = new TonelabSession(() => [], null, null, TonelabSessionTests.Quick) { KeepGameOnExit = () => keep };
        Assert.False(session.KeepGameRunningOnExit);
        keep = true;
        Assert.True(session.KeepGameRunningOnExit);

        var module = File.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "DotCharter.Presentation", "Dialogs", "DialogsModule.cs"));
        Assert.Contains("KeepGameOnExit = () => sp.GetService<IConfigurationService>()?.LoadAppConfig().KeepRocksmithRunning == true", module,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Tail_KeepsTheLastNonEmptyLines()
    {
        Assert.Equal("", TonelabBootGate.Tail(null));
        Assert.Equal("b\nc", TonelabBootGate.Tail("a\r\nb\r\n\r\nc\r\n", 2));
        Assert.Equal(TonelabBootGate.TailLines, TonelabBootGate.Tail(string.Join("\n", Enumerable.Range(0, 50))).Split('\n').Length);
    }

    /// <summary>Awaits the ready poll until no retry replaced it.</summary>
    private async Task AwaitReadyPoll(TonelabSession session)
    {
        Task seen;
        do
        {
            seen = session.ReadyPoll;
            await seen.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        }
        while (!ReferenceEquals(seen, session.ReadyPoll));
    }

    /// <summary>A session whose waits pass at once once the log says ready, and otherwise wait until the session cancels them.</summary>
    private static TonelabSession Session(Launcher launcher, Func<string?> log, ExitSwitch exits, FakeAppLogger logger) =>
        new(() => [], null, logger, TonelabSessionTests.Quick, time: TonelabSessionTests.ReplyClock)
        {
            Launcher = launcher,
            ReadLog = _ => log(),
            Delay = (_, token) => (log() ?? "").Contains(TonelabBootGate.ReadyMarker, StringComparison.Ordinal)
                ? Task.CompletedTask
                : Task.Delay(Timeout.Infinite, token),
            WaitForExit = exits.WaitAsync,
            ExitCode = _ => -1073741819
        };

    /// <summary>Each fake game's exit, completed by the test.</summary>
    private sealed class ExitSwitch
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<int, TaskCompletionSource> _exits = new();

        public Task WaitAsync(int pid, CancellationToken token) => For(pid).Task.WaitAsync(token);

        public void Exit(int pid) => For(pid).TrySetResult();

        public void Reset(int pid) => _exits[pid] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        private TaskCompletionSource For(int pid) => _exits.GetOrAdd(pid, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
    }

    private sealed class Launcher(IReadOnlyList<int> pids) : IGameToneLauncher
    {
        public List<string> Calls { get; } = [];

        public Action<int>? OnLaunch { get; set; }

        public Task? Hold { get; init; }

        public string? BootLog { get; init; } = LogPath;

        public async Task<IGameToneLaunch?> LaunchAsync(CancellationToken ct)
        {
            lock (Calls) Calls.Add("launch");
            if (Hold is { } hold) await hold.WaitAsync(ct);
            if (Calls.Count > pids.Count) return null;
            var pid = pids[Calls.Count - 1];
            OnLaunch?.Invoke(pid);
            return new Launch(pid, BootLog);
        }
    }

    private sealed class Launch(int pid, string? bootLog) : IGameToneLaunch
    {
        public int ProcessId => pid;

        public bool GameOpensNoAudioDevice => true;

        public bool StartedByApp => true;

        public string? BootLogPath => bootLog;

        public async Task EndAsync(Func<CancellationToken, Task<bool>> sendQuit, CancellationToken ct) => await sendQuit(ct);
    }
}
