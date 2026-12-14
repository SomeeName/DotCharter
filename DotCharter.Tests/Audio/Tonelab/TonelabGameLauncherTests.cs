using DotCharter.Tone.Audio.Tonelab;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Audio.Tonelab;

/// <summary>
///     The public launcher over fakes: start or attach, inject through the helper, RS_ASIO.ini
///     around it, and the quit sequence (quit, a grace, only then the process is ended, then the ini
///     back). A game the user started is never closed.
/// </summary>
public sealed class TonelabGameLauncherTests
{
    private const string GameDir = @"C:\Games\Rocksmith2014";

    private static readonly byte[] UserIni = [0xEF, 0xBB, 0xBF, .. "[Config]\r\nEnableAsio=1\r\n[Asio.Output]\r\nDriver=Focusrite USB ASIO\r\n"u8.ToArray()];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly MemoryTonelabFileSystem _files = new();
    // Upper bound for waits that only matter when the test is already failing: a loaded gate can starve the pool
    // for seconds, and EndStartedGameOnExit gives up (without the quit) when its cap elapses first.
    private static readonly TimeSpan NeverFires = TimeSpan.FromSeconds(60);

    private readonly FakeAppLogger _logger = new();

    private readonly FakeBuildProbe _builds = new();

    private string IniPath => Path.Combine(GameDir, RsAsioIniGuard.IniName);

    private string BackupPath => Path.Combine(GameDir, RsAsioIniGuard.BackupName);

    private TonelabGameLauncher Launcher(FakeRocksmith game, FakeHelperRunner? runner = null, IRocksmithStarter? mirror = null,
        bool steamRunning = true, Func<string, bool>? isMirrorExe = null)
    {
        _files.WriteAllBytes(IniPath, UserIni);
        IReadOnlyList<IRocksmithStarter> starters = mirror is null ? [game] : [mirror, game];
        return new TonelabGameLauncher(new TonelabInjectHelper(@"C:\DC\tools\tonelab\tonelab-launch.exe", @"C:\DC\tools\tonelab\tonelab.dll",
                runner ?? FakeHelperRunner.Ok()), starters, game, new RsAsioIniGuard(_files, () => game.Running, GameDir), _logger,
            _builds, (_, _) => Task.CompletedTask)
        {
            QuitGrace = TimeSpan.FromMilliseconds(200),
            SteamRunning = () => steamRunning,
            IsMirrorExe = isMirrorExe ?? (_ => false)
        };
    }

    private void AssertIniIsTheUsers()
    {
        Assert.False(_files.Exists(BackupPath), "the backup was never put back");
        Assert.Equal(UserIni, _files.ReadAllBytes(IniPath));
    }

    [Fact]
    public async Task ExitDuringInjection_DoesNotResurrectCurrentLaunch()
    {
        var game = new FakeRocksmith();
        var injected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeHelperRunner(new HelperProcessRun(0, "ok", false)) { Hold = injected.Task };
        var launcher = Launcher(game, runner);
        var starting = launcher.LaunchAsync(Ct);
        Assert.Single(runner.Calls);
        Assert.NotNull(launcher.Current);
        game.Exit();
        injected.SetResult();
        await starting.WaitAsync(NeverFires, Ct);
        await launcher.ExitWatch.WaitAsync(NeverFires, Ct);
        Assert.Null(launcher.Current);
        AssertIniIsTheUsers();
    }

    [Fact]
    public async Task NoGameRunning_BacksUpTheIni_StartsTheGame_AndInjectsItsPid()
    {
        var game = new FakeRocksmith();
        var runner = FakeHelperRunner.Ok();
        var launcher = Launcher(game, runner);

        var launch = await launcher.LaunchAsync(Ct);

        Assert.NotNull(launch);
        Assert.Equal(1, game.Starts);
        Assert.Equal(game.Pid, launch.ProcessId);
        Assert.True(launch.StartedByApp);
        Assert.True(launch.GameOpensNoAudioDevice);
        Assert.Same(launch, launcher.Current);
        Assert.Equal(["--inject", "4242", "--dll", @"C:\DC\tools\tonelab\tonelab.dll"], Assert.Single(runner.Calls).Arguments);
        Assert.Equal(RsAsioIniGuard.DriverlessIni, _files.ReadAllBytes(IniPath));
        Assert.Equal(UserIni, _files.ReadAllBytes(BackupPath));
    }

    [Fact]
    public async Task StartingAgain_WhileTheGameItStartedStillRuns_ReusesThatLaunch_SoQuitStillEndsIt()
    {
        var game = new FakeRocksmith { HonoursQuit = true };
        var runner = FakeHelperRunner.Ok();
        var launcher = Launcher(game, runner);
        var first = (await launcher.LaunchAsync(Ct))!;

        // the session gave up on a hung boot; the user presses Start again
        var again = await launcher.LaunchAsync(Ct);

        Assert.Same(first, again);
        Assert.True(again!.StartedByApp);
        Assert.Equal(1, game.Starts);
        Assert.Single(runner.Calls);   // already injected: no second injection
        await again.EndAsync(game.SendQuit, Ct);
        Assert.False(game.Running);
        AssertIniIsTheUsers();
    }

    [Fact]
    public async Task QuitHonoured_EndsNothing_AndTheIniComesBackByteIdentical()
    {
        var game = new FakeRocksmith { HonoursQuit = true };
        var launch = (await Launcher(game).LaunchAsync(Ct))!;

        await launch.EndAsync(game.SendQuit, Ct);

        Assert.False(game.Running);
        Assert.Equal(0, game.Kills);
        AssertIniIsTheUsers();
    }

    [Fact]
    public async Task QuitIgnored_TheGameIsEndedAfterTheGrace_ThenTheIniComesBack()
    {
        var game = new FakeRocksmith { HonoursQuit = false };
        var launcher = Launcher(game);
        var launch = (await launcher.LaunchAsync(Ct))!;

        var grace = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        game.ExitWait = timeout =>
        {
            Assert.Equal(launcher.QuitGrace, timeout);
            return grace.Task;
        };
        var ending = launch.EndAsync(game.SendQuit, Ct);
        Assert.False(ending.IsCompleted);
        Assert.Equal(0, game.Kills);
        Assert.True(_files.Exists(BackupPath));
        grace.SetResult(false);
        await ending.WaitAsync(NeverFires, Ct);

        Assert.Equal(1, game.Kills);
        AssertIniIsTheUsers();
        Assert.Null(launcher.Current);
    }

    [Fact]
    public async Task QuitThatCannotBeSent_EndsTheGameItStarted()
    {
        var game = new FakeRocksmith();
        var launch = (await Launcher(game).LaunchAsync(Ct))!;

        await launch.EndAsync(_ => Task.FromResult(false), Ct);

        Assert.Equal(1, game.Kills);
        AssertIniIsTheUsers();
    }

    [Fact]
    public async Task AGameTheUserStarted_IsInjected_TheIniUntouched_AndItIsNeverClosed()
    {
        var game = new FakeRocksmith();
        game.RunByUser();
        var launcher = Launcher(game);

        var launch = (await launcher.LaunchAsync(Ct))!;
        Assert.Equal(0, game.Starts);
        Assert.False(launch.StartedByApp);
        Assert.False(launch.GameOpensNoAudioDevice);   // it holds RS ASIO's device
        Assert.Null(launcher.Current);
        Assert.Equal(UserIni, _files.ReadAllBytes(IniPath));
        Assert.False(_files.Exists(BackupPath));

        var quitSent = false;
        await launch.EndAsync(_ => Task.FromResult(quitSent = true), Ct);
        Assert.False(quitSent);
        Assert.Equal(0, game.Kills);
        Assert.True(game.Running);
    }

    [Fact]
    public async Task AGameFolderWithAnUnknownBuild_IsRefused_BeforeAnyStartOrInjection()
    {
        var game = new FakeRocksmith();
        var runner = FakeHelperRunner.Ok();
        var mirror = new FakeMirrorStarter(RocksmithStart.Running(5150), game);
        var launcher = Launcher(game, runner, mirror);
        _builds.FolderBuild = RocksmithBuild.Unknown;

        Assert.Null(await launcher.LaunchAsync(Ct));
        Assert.Equal(GameToneLaunchFailure.UnknownGameBuild, launcher.LastFailure);
        Assert.Equal(0, mirror.Starts);
        Assert.Equal(0, game.Starts);
        Assert.Empty(runner.Calls);
        Assert.False(game.Running);
        AssertIniIsTheUsers();
    }

    [Fact]
    public async Task AGameFolderWithTheLearnAndPlayBuild_IsStarted_AndInjected()
    {
        var game = new FakeRocksmith();
        var runner = FakeHelperRunner.Ok();
        var mirror = new FakeMirrorStarter(RocksmithStart.Running(5150), game);
        var launcher = Launcher(game, runner, mirror);
        _builds.FolderBuild = RocksmithBuild.LearnAndPlay;

        Assert.NotNull(await launcher.LaunchAsync(Ct));
        Assert.Equal(GameToneLaunchFailure.None, launcher.LastFailure);
        Assert.Equal(1, mirror.Starts);
        Assert.Equal(["--inject", "5150", "--dll", @"C:\DC\tools\tonelab\tonelab.dll"], Assert.Single(runner.Calls).Arguments);
    }

    [Fact]
    public async Task ALearnAndPlayGameTheUserStarted_IsInjected()
    {
        var game = new FakeRocksmith();
        game.RunByUser();
        var runner = FakeHelperRunner.Ok();
        var launcher = Launcher(game, runner);
        _builds.ProcessBuild = RocksmithBuild.LearnAndPlay;

        Assert.NotNull(await launcher.LaunchAsync(Ct));
        Assert.Equal(GameToneLaunchFailure.None, launcher.LastFailure);
        Assert.Single(runner.Calls);
        Assert.Equal(0, game.Starts);
        Assert.True(game.Running);
    }

    [Fact]
    public async Task AnUnknownGameTheUserStarted_IsNotInjected_AndKeepsRunning()
    {
        var game = new FakeRocksmith();
        game.RunByUser();
        var runner = FakeHelperRunner.Ok();
        var launcher = Launcher(game, runner);
        _builds.ProcessBuild = RocksmithBuild.Unknown;

        Assert.Null(await launcher.LaunchAsync(Ct));
        Assert.Equal(GameToneLaunchFailure.UnknownGameBuild, launcher.LastFailure);
        Assert.Empty(runner.Calls);
        Assert.Equal(0, game.Starts);
        Assert.Equal(0, game.Kills);
        Assert.True(game.Running);
    }

    [Fact]
    public async Task NoKnownGameFolder_ChecksTheStartedProcess_AndEndsAnUnknownGameUninjected()
    {
        var game = new FakeRocksmith();
        var runner = FakeHelperRunner.Ok();
        var launcher = Launcher(game, runner);
        _builds.FolderKnown = false;
        _builds.ProcessBuild = RocksmithBuild.Unknown;

        Assert.Null(await launcher.LaunchAsync(Ct));
        Assert.Equal(GameToneLaunchFailure.UnknownGameBuild, launcher.LastFailure);
        Assert.Empty(runner.Calls);
        Assert.Equal(1, game.Kills);
        Assert.Null(launcher.Current);
        await launcher.ExitWatch.WaitAsync(NeverFires, Ct);
        AssertIniIsTheUsers();
    }

    [Fact]
    public async Task NoKnownGameFolder_InjectsAStartedLearnAndPlayGame()
    {
        var game = new FakeRocksmith();
        var runner = FakeHelperRunner.Ok();
        var launcher = Launcher(game, runner);
        _builds.FolderKnown = false;
        _builds.ProcessBuild = RocksmithBuild.LearnAndPlay;

        Assert.NotNull(await launcher.LaunchAsync(Ct));
        Assert.Equal(GameToneLaunchFailure.None, launcher.LastFailure);
        Assert.Single(runner.Calls);
        Assert.Equal(0, game.Kills);
        Assert.NotNull(launcher.Current);
    }

    [Fact]
    public async Task AGameThatExitsByItself_GetsTheIniBack()
    {
        var game = new FakeRocksmith();
        var launcher = Launcher(game);
        Assert.NotNull(await launcher.LaunchAsync(Ct));

        game.Exit();   // the user closed it, or it crashed
        await launcher.ExitWatch.WaitAsync(NeverFires, Ct);

        AssertIniIsTheUsers();
        Assert.Null(launcher.Current);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task AStartThatFails_PutsTheIniBack_AndLaunchesNothing(bool startWorks, bool showsProcess)
    {
        var game = new FakeRocksmith { StartWorks = startWorks, ShowsProcess = showsProcess };
        var launcher = Launcher(game);

        Assert.Null(await launcher.LaunchAsync(Ct));
        AssertIniIsTheUsers();
        Assert.Null(launcher.Current);
    }

    [Fact]
    public async Task AFailedInjection_EndsTheGameItWasFor_AndPutsTheIniBack()
    {
        var game = new FakeRocksmith();
        var launcher = Launcher(game, new FakeHelperRunner(new HelperProcessRun(8, "err inject-failed", false)));

        Assert.Null(await launcher.LaunchAsync(Ct));
        Assert.Equal(1, game.Kills);
        AssertIniIsTheUsers();
        Assert.Contains(_logger.Entries, e => e.Message.Contains("inject-failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AFailedInjection_IntoTheUsersGame_LeavesItRunning()
    {
        var game = new FakeRocksmith();
        game.RunByUser();
        var launcher = Launcher(game, new FakeHelperRunner(new HelperProcessRun(4, "err not-rocksmith", false)));

        Assert.Null(await launcher.LaunchAsync(Ct));
        Assert.Equal(0, game.Kills);
        Assert.True(game.Running);
    }

    [Fact]
    public async Task TheSessionsQuit_DrivesTheWholeSequence_ThroughTheLaunch()
    {
        using var mock = new TonelabGameMock();
        var quitReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        mock.Responder = command =>
        {
            if (command == "status") return "ok " + mock.Status;
            Assert.Equal("quit", command);
            quitReceived.TrySetResult();
            return "ok";
        };
        var game = new FakeRocksmith { Pid = mock.ProcessId, HonoursQuit = false };
        var launcher = Launcher(game);
        using var session = new TonelabSession(() => [], null, null, TonelabSessionTests.Quick, time: TonelabSessionTests.ReplyClock)
        {
            Launcher = launcher,
            Delay = (_, _) => Task.CompletedTask,
            ReadLog = _ => $"tonelab M2 loaded into pid {mock.ProcessId}\nready: profile loaded\n"
        };

        Assert.Equal(TonelabSessionState.Starting, await session.LaunchAsync(Ct));   // the log, not the pipe, is asked first
        await session.ReadyPoll;
        Assert.Equal(TonelabSessionState.Ready, session.State);
        Assert.False(session.GameHoldsAudioDevice);
        Assert.True((await session.QuitAsync(Ct)).IsOk);

        await quitReceived.Task.WaitAsync(NeverFires, Ct);
        Assert.Single(mock.Commands(), command => command == "quit");
        Assert.Equal(1, game.Kills);   // the mock answers ok but does not exit
        AssertIniIsTheUsers();
    }

    [Fact]
    public async Task TheMirrorStart_InjectsItsPidAtOnce_LeavesTheLiveIniAlone_AndRestoresNothing()
    {
        var game = new FakeRocksmith { Pid = 5150 };
        var mirror = new FakeMirrorStarter(RocksmithStart.Running(5150), game);
        var runner = FakeHelperRunner.Ok();
        var launcher = Launcher(game, runner, mirror);

        var launch = await launcher.LaunchAsync(Ct);

        Assert.NotNull(launch);
        Assert.Equal(1, mirror.Starts);
        Assert.Equal(0, game.Starts);   // Steam is never asked
        Assert.Equal(["--inject", "5150", "--dll", @"C:\DC\tools\tonelab\tonelab.dll"], Assert.Single(runner.Calls).Arguments);
        Assert.True(launch.GameOpensNoAudioDevice);
        Assert.Equal(UserIni, _files.ReadAllBytes(IniPath));
        Assert.False(_files.Exists(BackupPath));

        await launch.EndAsync(game.SendQuit, Ct);
        Assert.Equal(0, game.Kills);
        Assert.Equal(UserIni, _files.ReadAllBytes(IniPath));
        Assert.Equal(GameToneLaunchFailure.None, launcher.LastFailure);
    }

    [Fact]
    public async Task NoMirrorPossible_FallsBackToSteam_WithTheIniSwap()
    {
        var game = new FakeRocksmith();
        var mirror = new FakeMirrorStarter(RocksmithStart.NotHere("CrossVolume"), game);
        var launcher = Launcher(game, mirror: mirror);

        var launch = await launcher.LaunchAsync(Ct);

        Assert.NotNull(launch);
        Assert.Equal(1, game.Starts);
        Assert.Equal(RsAsioIniGuard.DriverlessIni, _files.ReadAllBytes(IniPath));
        game.Exit();
        await launcher.ExitWatch.WaitAsync(NeverFires, Ct);
        AssertIniIsTheUsers();
    }

    [Fact]
    public async Task SteamNotRunning_RefusesTheLaunchWithThatReason_AndDoesNotFallBack()
    {
        var game = new FakeRocksmith();
        var mirror = new FakeMirrorStarter(RocksmithStart.Refused(GameToneLaunchFailure.SteamNotRunning, "Steam is not running"), game);
        var runner = FakeHelperRunner.Ok();
        var launcher = Launcher(game, runner, mirror);

        Assert.Null(await launcher.LaunchAsync(Ct));

        Assert.Equal(GameToneLaunchFailure.SteamNotRunning, launcher.LastFailure);
        Assert.Equal(0, game.Starts);
        Assert.Empty(runner.Calls);
        Assert.Equal(UserIni, _files.ReadAllBytes(IniPath));
        Assert.Contains(_logger.Entries, e => e.Message.Contains("SteamNotRunning", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SteamNotRunning_StopsEveryStart_EvenTheSteamFallback_WithThatReason(bool mirrorPossible)
    {
        var game = new FakeRocksmith();
        var mirror = new FakeMirrorStarter(mirrorPossible ? RocksmithStart.Running(4242) : RocksmithStart.NotHere("CrossVolume"), game);
        var runner = FakeHelperRunner.Ok();
        var launcher = Launcher(game, runner, mirror, steamRunning: false);

        Assert.Null(await launcher.LaunchAsync(Ct));

        Assert.Equal(GameToneLaunchFailure.SteamNotRunning, launcher.LastFailure);
        Assert.Equal(0, mirror.Starts);
        Assert.Equal(0, game.Starts);
        Assert.Empty(runner.Calls);
        Assert.Equal(UserIni, _files.ReadAllBytes(IniPath));
        Assert.Contains(_logger.Entries, e => e.Message.Contains("SteamNotRunning", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SteamRunning_TakesTheNormalPath_ThroughTheSteamFallback()
    {
        var game = new FakeRocksmith();
        var mirror = new FakeMirrorStarter(RocksmithStart.NotHere("CrossVolume"), game);
        var launcher = Launcher(game, mirror: mirror, steamRunning: true);

        Assert.NotNull(await launcher.LaunchAsync(Ct));

        Assert.Equal(GameToneLaunchFailure.None, launcher.LastFailure);
        Assert.Equal(1, game.Starts);
        game.Exit();
        await launcher.ExitWatch.WaitAsync(NeverFires, Ct);
    }

    [Fact]
    public async Task AGameAlreadyRunning_IsAttached_WithoutAskingForSteam()
    {
        var game = new FakeRocksmith();
        game.RunByUser();
        var launcher = Launcher(game, steamRunning: false);

        var launch = await launcher.LaunchAsync(Ct);

        Assert.NotNull(launch);
        Assert.False(launch.StartedByApp);
        Assert.Equal(GameToneLaunchFailure.None, launcher.LastFailure);
    }

    [Fact]
    public void TheAppsLauncher_TriesTheMirrorFirst_AndSteamOnlyAsTheFallback()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the mirror is Windows-only");
        var launcher = TonelabGameLauncher.Create(new TonelabInstall(@"C:\DC\tools\tonelab\tonelab-launch.exe", @"C:\DC\tools\tonelab\tonelab.dll"),
            _logger);

        Assert.Collection(launcher.Starters,
            first => Assert.False(Assert.IsType<MirrorRocksmithStarter>(first).UsesLiveGameFolder),
            last => Assert.True(Assert.IsType<SteamRocksmithStarter>(last).UsesLiveGameFolder));
        Assert.Equal(TimeSpan.FromSeconds(10), launcher.QuitGrace);
        Assert.Equal(RocksmithGame.IsSteamRunning, launcher.SteamRunning);
        Assert.True(TonelabGameLauncher.ExitCap > launcher.QuitGrace, "an app exit must outlast the quit grace");
    }

    [Fact]
    public void Registration_NeedsBothFilesUnderToolsTonelab()
    {
        var root = @"C:\DC";
        var helper = Path.Combine(root, "tools", "tonelab", "tonelab-launch.exe");
        var dll = Path.Combine(root, "tools", "tonelab", "tonelab.dll");

        var both = new ServiceCollection();
        both.AddSingleton<IAppLogger>(_logger);
        Assert.True(TonelabGameLauncher.Register(both, root, p => p == helper || p == dll));
        using var provider = both.BuildServiceProvider();
        Assert.IsType<TonelabGameLauncher>(Assert.Single(provider.GetServices<IGameToneLauncher>()));

        foreach (var only in new[] { helper, dll })
        {
            var services = new ServiceCollection();
            Assert.False(TonelabGameLauncher.Register(services, root, p => p == only));
            Assert.Empty(services);
        }
    }

    [Fact]
    public void TheAppRegistersIt_RestoresAtStartup_AndEndsItsGameOnBothExitPaths()
    {
        static string Read(params string[] parts) => SourceText.StripCommentLines(File.ReadAllText(Path.Combine([TestPaths.RepoRoot(), .. parts])));
        var dialogs = Read("DotCharter.Presentation", "Dialogs", "DialogsModule.cs");
        Assert.Contains("TonelabGameLauncher.Register(services, DotCharter.Tone.Infrastructure.Storage.InstallLocation.InstallRoot)",
            dialogs, StringComparison.Ordinal);
        Assert.Contains("sp.GetServices<DotCharter.Tone.Audio.Tonelab.IGameToneLauncher>()", dialogs, StringComparison.Ordinal);
        Assert.Contains("TonelabGameLauncher.RestoreLeftIniAtStartup(", Read("DotCharter.UI", "AppStartupSequence.cs"), StringComparison.Ordinal);
        // The window's close runs before BOTH exit paths (TerminateNow and the clean shutdown).
        var close = Read("DotCharter.UI", "Views", "MainWindow.axaml.cs");
        Assert.Contains("TonelabGameLauncher.EndStartedGameOnExit(CompositionRoot())", close, StringComparison.Ordinal);
        Assert.True(close.IndexOf("TonelabGameLauncher.EndStartedGameOnExit(", StringComparison.Ordinal)
            < close.IndexOf("AppShutdown.TryBeginCleanShutdown()", StringComparison.Ordinal), "the game must end before the exit path is chosen");
    }

    /// <summary>#1233: a game still running from DotCharter's mirror (kept by the setting) is adopted as DotCharter's own, without a start.</summary>
    [Fact]
    public async Task AGameRunningFromTheMirror_IsAdopted_NotStartedAgain_AndQuitStillEndsIt()
    {
        const string mirrorExe = @"C:\Data\tonelab\game\Rocksmith2014.exe";
        var game = new FakeRocksmith { ImagePath = mirrorExe };
        game.RunByUser();
        var runner = FakeHelperRunner.Ok();
        var launcher = Launcher(game, runner, isMirrorExe: exe => exe == mirrorExe);

        var launch = (await launcher.LaunchAsync(Ct))!;

        Assert.Equal(0, game.Starts);
        Assert.Single(runner.Calls);   // tonelab answers ok: it is loaded already
        Assert.True(launch.StartedByApp);
        Assert.True(launch.GameOpensNoAudioDevice);
        Assert.Null(launch.BootLogPath);
        Assert.False(launch.UsesLiveGameFolder);
        Assert.Same(launch, launcher.Current);
        await launch.EndAsync(game.SendQuit, Ct);
        Assert.False(game.Running);

        var users = new FakeRocksmith { ImagePath = @"E:\Games\Rocksmith2014\Rocksmith2014.exe" };
        users.RunByUser();
        Assert.False((await Launcher(users, isMirrorExe: exe => exe == mirrorExe).LaunchAsync(Ct))!.StartedByApp);
    }

    [Fact]
    public void IsMirrorExe_KnowsBothMirrors_AndNothingElse()
    {
        Assert.True(TonelabGameMirror.IsMirrorExe(Path.Combine(TonelabGameMirror.DefaultRoot, "Rocksmith2014.exe"), null));
        Assert.True(TonelabGameMirror.IsMirrorExe(@"E:\tonelab-game\ROCKSMITH2014.EXE", @"E:\Games\Rocksmith2014"));
        Assert.False(TonelabGameMirror.IsMirrorExe(@"E:\Games\Rocksmith2014\Rocksmith2014.exe", @"E:\Games\Rocksmith2014"));
        Assert.False(TonelabGameMirror.IsMirrorExe(Path.Combine(TonelabGameMirror.DefaultRoot, "other.exe"), null));
        Assert.False(TonelabGameMirror.IsMirrorExe(null, null));
    }

    /// <summary>#1233: with "keep Rocksmith running" on, a mirror game stays up at its idle frame cap; off, or on the live folder, it ends as before.</summary>
    [Fact]
    public async Task OnExit_TheKeepSetting_KeepsOnlyAMirrorGame()
    {
        var game = new FakeRocksmith { Pid = 5150 };
        var launcher = Launcher(game, mirror: new FakeMirrorStarter(RocksmithStart.Running(5150), game));
        await launcher.LaunchAsync(Ct);
        var kept = new FakeTonelabSession { KeepGameRunningOnExit = true };
        TonelabGameLauncher.EndStartedGameOnExit([launcher], () => kept, NeverFires, _logger);
        Assert.Equal(0, kept.Quits);
        Assert.Equal([TonelabSession.IdleHiddenFps], kept.HiddenFrameCaps);

        var off = new FakeTonelabSession();
        TonelabGameLauncher.EndStartedGameOnExit([launcher], () => off, NeverFires, _logger);
        Assert.Equal(1, off.Quits);

        var steamGame = new FakeRocksmith();
        var steam = Launcher(steamGame);
        await steam.LaunchAsync(Ct);
        var liveFolder = new FakeTonelabSession { KeepGameRunningOnExit = true };
        TonelabGameLauncher.EndStartedGameOnExit([steam], () => liveFolder, NeverFires, _logger);
        Assert.Equal(1, liveFolder.Quits);
    }

    [Fact]
    public async Task OnExit_OnlyAGameTheAppStarted_IsEnded_AndTheSessionIsNotBuiltForNothing()
    {
        var idle = Launcher(new FakeRocksmith());
        var built = 0;
        TonelabGameLauncher.EndStartedGameOnExit([idle], () =>
        {
            built++;
            return null;
        }, NeverFires, _logger);
        Assert.Equal(0, built);

        var game = new FakeRocksmith();
        var launcher = Launcher(game);
        await launcher.LaunchAsync(Ct);
        var session = new FakeTonelabSession();
        TonelabGameLauncher.EndStartedGameOnExit([launcher], () => session, NeverFires, _logger);
        Assert.Equal(1, session.Quits);
    }
}
