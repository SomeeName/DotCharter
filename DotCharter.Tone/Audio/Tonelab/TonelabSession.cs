using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DotCharter.Tone.Audio.Tonelab;

/// <summary>Whether a tonelab game side is there to take commands.</summary>
public enum TonelabSessionState
{
    Disconnected,

    /// <summary>The pipe answers but <c>status</c> says <c>starting</c>.</summary>
    Starting,

    Ready
}

/// <summary>
///     The app's one tonelab session: which game process it talks to, whether that answers,
///     and the commands. Starting the game and injecting the DLL is NOT here
///     (<see cref="IGameToneLauncher" />); this attaches to a game side that is up.
/// </summary>
public interface ITonelabSession
{
    TonelabSessionState State { get; }

    int? ProcessId { get; }

    TonelabStatus? LastStatus { get; }

    /// <summary>The audio insert's counters while it is open, else null (also null in every build without the native module).</summary>
    ExternalInsertStats? AudioStats { get; }

    /// <summary>
    ///     Routes the live input through the game (the audio insert) while ANY owner asks for it
    ///     and the session is ready; the last owner to let go hands it back to the rig. Owners are
    ///     a set, not a count: the same <paramref name="owner" /> asking twice is one claim, so the
    ///     Tone Designer and the editor's preview never take the route from each other. Each
    ///     in-game preview claims it with its first accepted tone and lets go on restore, so
    ///     attaching alone never takes the guitar away. May re-clock the device to the game's
    ///     rate: never call it on the UI thread.
    /// </summary>
    void RouteAudio(object owner, bool on);

    /// <summary>Whether any owner routes the live input through the game now (a live in-game preview).</summary>
    bool IsRoutingAudio { get; }

    /// <summary>
    ///     Takes the game's audio exchange for an OFFLINE render (<see cref="TonelabOfflineRenderer" />):
    ///     null while a preview is applying or holds a tone, because the game has one tone and one exchange. While the lease
    ///     is held a route claim is recorded, the insert stays closed until the lease ends, and the lease reads
    ///     <see cref="ITonelabAudioLease.Interrupted" />. Pending previews wait until the lease's final restore and disposal. One lease at a time.
    /// </summary>
    ITonelabAudioLease? TryLeaseAudio();

    /// <summary>
    ///     Like <see cref="TryLeaseAudio" />, but a live in-game preview is paused instead of refusing: once its pending writes
    ///     are done, its route is taken back and the tone it put in the game is kept; <see cref="ITonelabAudioLease.ResumeAsync" />
    ///     sends that tone again and gives the route back. Null only while another lease is held.
    /// </summary>
    Task<ITonelabAudioLease?> TakeOverAudioAsync(CancellationToken ct = default) => Task.FromResult(TryLeaseAudio());

    /// <summary>
    ///     Whether the game plays the tone it accepted last: <see cref="TonelabToneLoadState.Active" /> once it says so,
    ///     <see cref="TonelabToneLoadState.Failed" /> when it gave up on it or kept it pending past
    ///     <see cref="TonelabToneLoadReports.LoadTimeout" /> (an automatic restart may then be under way, see
    ///     <see cref="RecoveringToneLoad" />), <see cref="TonelabToneLoadState.Unknown" /> when nothing tells or a newer tone
    ///     replaced it. Completes when the session's own watch of that tone ends.
    /// </summary>
    Task<TonelabToneLoadState> LastToneLoadAsync() => Task.FromResult(TonelabToneLoadState.Unknown);

    /// <summary>Raised on any thread whenever <see cref="State" /> changes, and after a failed <c>status</c> (so a reason that rests on <see cref="LastStatus" /> is re-read).</summary>
    event EventHandler? StateChanged;

    /// <summary>
    ///     Finds a running game side when none is attached (several: the NEWEST process), then
    ///     asks it <c>status</c>.
    /// </summary>
    Task<TonelabSessionState> ProbeAsync(CancellationToken ct = default);

    /// <summary>Drops the current game side (if any) and probes again: the user's Reconnect.</summary>
    Task<TonelabSessionState> ReconnectAsync(CancellationToken ct = default);

    /// <summary>Whether an <see cref="IGameToneLauncher" /> is registered (only when the install carries <c>tools/tonelab/</c>).</summary>
    bool CanLaunch { get; }

    /// <summary>Has the launcher start (or inject into) the game, then attaches to it; Disconnected without a launcher or on failure.</summary>
    Task<TonelabSessionState> LaunchAsync(CancellationToken ct = default);

    /// <summary>Why the last <see cref="LaunchAsync" /> failed (e.g. Steam is not running), for the reason the UI prints; None otherwise.</summary>
    GameToneLaunchFailure LastLaunchFailure { get; }

    /// <summary>Which launch attempt is running (1 = the first); a boot that hangs is quit and launched again, up to <see cref="TonelabSession.MaxLaunchAttempts" />.</summary>
    int LaunchAttempt => 1;

    /// <summary>How many attempts a launch gets in all.</summary>
    int MaxLaunchAttempts => 1;

    /// <summary>The game closed during its boot and the session is starting it once more by itself (the status says so).</summary>
    bool RestartingAfterExit => false;

    /// <summary>The user's setting: a game DotCharter started from its mirror keeps running when DotCharter closes, so the next preview adopts it.</summary>
    bool KeepGameRunningOnExit => false;

    /// <summary>
    ///     The game accepted a tone (<c>ok applied</c>) but never played it: it reported the tone pending past
    ///     <see cref="TonelabToneLoadReports.LoadTimeout" /> or gave up on it, so the player hears its fallback. Cleared when the game
    ///     reports a tone active again. Raised and cleared through <see cref="StateChanged" />.
    /// </summary>
    bool ToneLoadFailed => false;

    /// <summary>A failed tone load is being recovered: the game DotCharter started is quit and started again.</summary>
    bool RecoveringToneLoad => false;

    Task<TonelabSessionState> AttachAsync(int processId, CancellationToken ct = default);

    Task<TonelabResult> ApplyToneFileAsync(string path, CancellationToken ct = default);

    Task<TonelabResult> SetKnobAsync(string gearSlot, string knobKey, float value, CancellationToken ct = default);

    Task<TonelabResult> RestoreToneAsync(CancellationToken ct = default);

    /// <summary><c>tone dump &lt;path&gt;</c>: the game writes its active tone (e.g. the song's) to <paramref name="path" /> as JSON.</summary>
    Task<TonelabResult> DumpToneAsync(string path, CancellationToken ct = default);

    Task<TonelabResult> MuteMixAsync(bool on, CancellationToken ct = default);

    Task<TonelabResult> ShowWindowAsync(bool show, CancellationToken ct = default);

    /// <summary>
    ///     Ends the session. A game DotCharter started: <c>quit</c>, a few seconds to exit, only then
    ///     the process is ended, then RS_ASIO.ini goes back (<see cref="IGameToneLaunch.EndAsync" />).
    ///     A game the user started is only detached: nothing is sent, it keeps running.
    /// </summary>
    Task<TonelabResult> QuitAsync(CancellationToken ct = default);

    /// <summary><c>perf hidden_fps|visible_fps &lt;n&gt;</c>: the game's main-loop cap (0 = none).</summary>
    Task<TonelabResult> SetFrameCapAsync(bool whileHidden, int framesPerSecond, CancellationToken ct = default);

    /// <summary>
    ///     Whether the game holds an audio device of its own: true when the user started it (RS ASIO), false
    ///     for a launch with <c>--no-rsasio</c>. Only then does DotCharter's own ASIO device collide with it.
    /// </summary>
    bool GameHoldsAudioDevice { get; }
}

/// <summary>
///     <see cref="ITonelabSession" /> over <see cref="TonelabPipeClient" />. A command that
///     finds the pipe gone flips the state to <see cref="TonelabSessionState.Disconnected" />;
///     a later <see cref="ProbeAsync" /> or command reconnects. When the game reports ready
///     and an <see cref="IExternalProcessInsert" /> exists, the insert is opened on the
///     game's shared memory and closed again when the session ends.
/// </summary>
public sealed class TonelabSession : ITonelabSession, IDisposable
{
    private readonly Func<IReadOnlyList<int>> _discover;
    private readonly Func<int, DateTime?> _startTime;
    private readonly IExternalProcessInsert? _insert;
    private readonly IAppLogger? _logger;
    private readonly TonelabTimeouts _timeouts;
    private readonly TimeProvider _time;
    private readonly object _sync = new();
    private TonelabPipeClient? _client;
    private TonelabSessionState _state;
    private CancellationTokenSource? _readyPoll;
    private CancellationTokenSource? _exitWatch;
    private IGameToneLaunch? _launch;
    private readonly HashSet<object> _routeOwners = new(ReferenceEqualityComparer.Instance);
    private AudioLease? _lease;
    private Task<TonelabToneLoadState> _toneLoad = Task.FromResult(TonelabToneLoadState.Unknown);
    private bool _startGaveUp;
    private int? _bootPid;
    private Task<TonelabSessionState>? _launching;
    private bool _bootExitRetried;
    private bool _retrying;
    private TonelabPipeClient? _raisedFrameCapOn;
    private (int Pid, int Code)? _lastExit;
    private CancellationTokenSource? _loadWatch;
    private int _recoveryPhase;
    private DateTime? _lastRecovery;
    private TonelabPipeClient? _noToneStateOn;

    /// <summary>The app's session, over the native audio insert when the build has one.</summary>
    public TonelabSession(IAppLogger logger, IEnumerable<IGameToneLauncher> launchers, IExternalProcessInsert? insert)
        : this(DiscoverRunningGames, insert, logger, null, ProcessStartTime)
    {
        Launcher = launchers.FirstOrDefault();
        WaitForExit = WaitForProcessExitAsync;
        DrivesFrameCap = true;
        WatchesToneLoad = true;
        IsGameForeground = GameWindowFocus.IsForeground;
        ExitCode = pid => _lastExit is { } exit && exit.Pid == pid ? exit.Code : null;
    }

    internal TonelabSession(Func<IReadOnlyList<int>> discover, IExternalProcessInsert? insert, IAppLogger? logger, TonelabTimeouts? timeouts,
        Func<int, DateTime?>? startTime = null, TimeProvider? time = null)
    {
        _discover = discover;
        _startTime = startTime ?? (_ => null);
        _insert = insert;
        _logger = logger;
        _timeouts = timeouts ?? TonelabTimeouts.Default;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>
    ///     How long the session keeps asking a STARTING game: the backoff between polls. Tonelab
    ///     answers <c>ok starting</c> until a profile is loaded (its launcher drives the game to the main
    ///     menu); its handover allows up to 120 s from the launch (~120 s here). After the last step the session stays Starting and
    ///     the user's Reconnect asks again.
    /// </summary>
    public static IReadOnlyList<TimeSpan> ReadyBackoff { get; } =
    [
        .. new[] { 250, 500, 1000, 2000 }.Select(ms => TimeSpan.FromMilliseconds(ms)),
        .. Enumerable.Repeat(TimeSpan.FromSeconds(4), 29)
    ];

    /// <summary>
    ///     The ready poll after a launch DotCharter started (tonelab's HANDOVER, step 4): <c>status</c>
    ///     every 250 ms for up to 60 s (ready is measured at ~18 s).
    /// </summary>
    public static IReadOnlyList<TimeSpan> LaunchReadyPoll { get; } = Enumerable.Repeat(TimeSpan.FromMilliseconds(250), 240).ToList();

    public GameToneLaunchFailure LastLaunchFailure { get; private set; }

    /// <summary>One try plus two retries when the game's boot hangs.</summary>
    public const int MaxAttempts = 3;

    public int LaunchAttempt { get; private set; } = 1;

    public int MaxLaunchAttempts => MaxAttempts;

    /// <summary>
    ///     The game's main-loop cap while hidden during a preview: tonelab ships 10 frames/s, and a tone change becomes audible
    ///     on a later frame, so the cap is raised before the first tone and put back when the preview ends.
    /// </summary>
    public const int PreviewHiddenFps = 60;

    /// <summary>tonelab's shipped hidden cap (<c>tonelab.ini</c> <c>hidden_fps=10</c>), put back once no preview drives the game.</summary>
    public const int IdleHiddenFps = 10;

    public bool RestartingAfterExit { get; private set; }

    public bool KeepGameRunningOnExit => KeepGameOnExit();

    /// <summary>Whether tone applies raise the hidden frame cap (<see cref="PreviewHiddenFps" />); on in the app, off for the protocol tests that pin exact command lists.</summary>
    internal bool DrivesFrameCap { get; init; }

    /// <summary>Reads the user's "keep Rocksmith running" setting; the app hands in the config's value.</summary>
    public Func<bool> KeepGameOnExit { get; init; } = () => false;

    public event EventHandler? StateChanged;

    /// <summary>At most one automatic restart for a failed tone load in this span (Reconnect is not limited).</summary>
    public static readonly TimeSpan RecoveryInterval = TimeSpan.FromMinutes(5);

    public bool ToneLoadFailed { get; private set; }

    public bool RecoveringToneLoad => Volatile.Read(ref _recoveryPhase) != 0;

    /// <summary>Whether an accepted tone is followed until the game plays it (the app's session; tests opt in).</summary>
    internal bool WatchesToneLoad { get; init; }

    /// <summary>Whether the game's window has the focus: an automatic recovery never restarts the game while the player is in it.</summary>
    internal Func<int, bool> IsGameForeground { get; init; } = _ => false;

    /// <summary>How many recoveries started (automatic and Reconnect).</summary>
    internal int LoadRecoveries { get; private set; }

    public Task<TonelabToneLoadState> LastToneLoadAsync() => Volatile.Read(ref _toneLoad);

    /// <summary>The running load watch (completed when none); lets a test await it.</summary>
    internal Task LoadWatch { get; private set; } = Task.CompletedTask;

    /// <summary>The last recovery restart (completed when none); lets a test await it.</summary>
    internal Task Recovery { get; private set; } = Task.CompletedTask;

    public bool CanLaunch => Launcher is not null;

    public bool GameHoldsAudioDevice => _launch?.GameOpensNoAudioDevice != true;

    internal IGameToneLauncher? Launcher { get; init; }

    /// <summary>The wait between ready polls; a test hands in one that does not sleep.</summary>
    internal Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    /// <summary>Reads tonelab's log for the boot gate; a test hands in a fake file.</summary>
    internal Func<string, string?> ReadLog { get; init; } = TonelabBootGate.ReadShared;

    /// <summary>The clock the boot gate's timeout runs on; a test hands in one its delay advances.</summary>
    internal Func<DateTime> Clock { get; init; } = () => DateTime.UtcNow;

    /// <summary>
    ///     Completes when the attached game process exits; null watches nothing (the internal
    ///     constructor's mock pids are not real processes). A test hands in one it completes.
    /// </summary>
    internal Func<int, CancellationToken, Task>? WaitForExit { get; init; }

    /// <summary>The exit code of a game that exited, when it is known; a test hands in its own.</summary>
    internal Func<int, int?> ExitCode { get; init; } = _ => null;

    /// <summary>The running exit watch, for a test to await.</summary>
    internal Task ExitWatch { get; private set; } = Task.CompletedTask;

    /// <summary>The running ready poll, for a test to await.</summary>
    internal Task ReadyPoll { get; private set; } = Task.CompletedTask;

    public TonelabSessionState State => _state;

    public int? ProcessId { get; private set; }

    public TonelabStatus? LastStatus { get; private set; }

    public ExternalInsertStats? AudioStats => _insert is { IsOpen: true } insert ? insert.ReadStats() : null;

    public async Task<TonelabSessionState> ProbeAsync(CancellationToken ct = default)
    {
        if (ProcessId is null)
        {
            if (ChooseNewest(_discover(), _startTime) is not { } pid) return SetState(TonelabSessionState.Disconnected);
            Use(pid);
        }

        return await RefreshStatusAsync(ct).ConfigureAwait(false);
    }

    public Task<TonelabSessionState> ReconnectAsync(CancellationToken ct = default)
    {
        // A game that stopped loading tones answers status as ready; only a restart recovers it.
        if (ToneLoadFailed && CanRestartGame) return RecoverToneLoadAsync(manual: true);
        Forget();
        _startGaveUp = false;
        LastLaunchFailure = GameToneLaunchFailure.None;
        return ProbeAsync(ct);
    }

    /// <summary>
    ///     Single-flight: a second Start while one runs (a double click, the toolbar and the designer) gets the same task, and a
    ///     game DotCharter already started or attached is used as it is; neither calls the launcher again nor resets the attempt count.
    /// </summary>
    public Task<TonelabSessionState> LaunchAsync(CancellationToken ct = default)
    {
        lock (_sync)
        {
            if (_retrying || _launching is { IsCompleted: false })
            {
                _logger?.Info(AppLogCategory.Audio, "tonelab: a start is already running; this Start waits for it.");
                return _launching is { IsCompleted: false } running ? running : Task.FromResult(_state);
            }

            if (_state != TonelabSessionState.Disconnected && _client is not null)
            {
                _logger?.Info(AppLogCategory.Audio, $"tonelab: Start while the session is {_state}; using the game it has.");
                return Task.FromResult(_state);
            }

            LaunchAttempt = 1;
            _bootExitRetried = false;
            RestartingAfterExit = false;
            return _launching = Task.Run(() => LaunchAttemptAsync(ct), CancellationToken.None);
        }
    }

    private async Task<TonelabSessionState> LaunchAttemptAsync(CancellationToken ct)
    {
        if (Launcher is not { } launcher) return SetState(TonelabSessionState.Disconnected);
        _startGaveUp = false;
        IGameToneLaunch? launch;
        try
        {
            launch = await launcher.LaunchAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A start that threw still has to say so where the user looks, not only in the log.
            _logger?.Warning(AppLogCategory.Audio, "tonelab: starting Rocksmith threw.", ex);
            LastLaunchFailure = GameToneLaunchFailure.StartFailed;
            return SetState(TonelabSessionState.Disconnected, announce: true);
        }

        // A launcher that gives no reason still failed: never leave the reason empty after a failed start.
        LastLaunchFailure = launch is not null ? GameToneLaunchFailure.None
            : launcher.LastFailure is GameToneLaunchFailure.None ? GameToneLaunchFailure.StartFailed
            : launcher.LastFailure;
        if (launch is null)
        {
            _logger?.Warning(AppLogCategory.Audio, "tonelab: the launcher did not start the game.");
            return SetState(TonelabSessionState.Disconnected, announce: true);
        }

        lock (_sync)
        {
            Use(launch.ProcessId);
            _launch = launch;
            if (launch is { StartedByApp: true, BootLogPath: not null })
            {
                // Publish the launch and boot state before its exit watcher can clear them.
                _bootPid = launch.ProcessId;
                _logger?.Info(AppLogCategory.Audio, $"tonelab: launch attempt {LaunchAttempt} of {MaxAttempts}: pid {launch.ProcessId}; no pipe use until its log says ready.");
                SetState(TonelabSessionState.Starting);
                StartReadyPoll();
                return TonelabSessionState.Starting;
            }
        }

        return await RefreshStatusAsync(ct).ConfigureAwait(false);
    }

    public Task<TonelabSessionState> AttachAsync(int processId, CancellationToken ct = default)
    {
        Use(processId);
        return RefreshStatusAsync(ct);
    }

    public async Task<TonelabResult> ApplyToneFileAsync(string path, CancellationToken ct = default)
    {
        await RaiseFrameCapAsync(ct).ConfigureAwait(false);
        var result = await RunAsync(c => c.ApplyFileAsync(path, ct)).ConfigureAwait(false);
        if (result.IsOk && WatchesToneLoad) WatchToneLoad(result.Detail);
        // A refused first tone leaves no preview driving the game: its cap goes back at once.
        if (!result.IsOk && !RoutingWanted) await LowerFrameCapAsync().ConfigureAwait(false);
        return result;
    }

    public Task<TonelabResult> SetKnobAsync(string gearSlot, string knobKey, float value, CancellationToken ct = default) =>
        RunAsync(c => c.KnobAsync(gearSlot, knobKey, value, ct));

    public async Task<TonelabResult> RestoreToneAsync(CancellationToken ct = default)
    {
        var result = await RunAsync(c => c.RestoreAsync(ct)).ConfigureAwait(false);
        await LowerFrameCapAsync().ConfigureAwait(false);
        return result;
    }

    /// <summary>Once per game process (a new pid sends it again): the hidden cap goes up before the first tone of a preview.</summary>
    private async Task RaiseFrameCapAsync(CancellationToken ct)
    {
        var client = _client;
        if (!DrivesFrameCap || client is null || ReferenceEquals(Volatile.Read(ref _raisedFrameCapOn), client)) return;
        var raised = await RunAsync(c => c.PerfAsync(true, PreviewHiddenFps, ct), refreshAfter: false).ConfigureAwait(false);
        if (raised.IsOk) Volatile.Write(ref _raisedFrameCapOn, client);
        else _logger?.Info(AppLogCategory.Audio, $"tonelab: the game kept its hidden frame cap ({raised.Outcome} {raised.Detail}); tone changes stay slower.");
    }

    /// <summary>The preview ended: the game goes back to tonelab's idle cap. Nothing is sent when the cap was never raised on this game.</summary>
    private async Task LowerFrameCapAsync()
    {
        var client = Volatile.Read(ref _raisedFrameCapOn);
        if (client is null || !ReferenceEquals(client, _client) || Interlocked.CompareExchange(ref _raisedFrameCapOn, null, client) != client) return;
        var lowered = await RunAsync(c => c.PerfAsync(true, IdleHiddenFps, CancellationToken.None), refreshAfter: false).ConfigureAwait(false);
        if (!lowered.IsOk) _logger?.Info(AppLogCategory.Audio, $"tonelab: the idle frame cap was not taken ({lowered.Outcome} {lowered.Detail}).");
    }

    public Task<TonelabResult> DumpToneAsync(string path, CancellationToken ct = default) => RunAsync(c => c.DumpAsync(path, ct));

    public Task<TonelabResult> SetFrameCapAsync(bool whileHidden, int framesPerSecond, CancellationToken ct = default) =>
        RunAsync(c => c.PerfAsync(whileHidden, framesPerSecond, ct));

    public Task<TonelabResult> MuteMixAsync(bool on, CancellationToken ct = default) => RunAsync(c => c.MixMuteAsync(on, ct));

    public Task<TonelabResult> ShowWindowAsync(bool show, CancellationToken ct = default) => RunAsync(c => c.WindowAsync(show, ct));

    public async Task<TonelabResult> QuitAsync(CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref _launch, null) is not { StartedByApp: true } launch)
        {
            Forget();
            return new TonelabResult(TonelabOutcome.Ok, "detached");
        }

        _bootPid = null;

        // Stop asking a game that is about to quit: no ready-poll status and no post-command refresh follows the quit.
        lock (_sync) _readyPoll?.Cancel();
        var quit = TonelabResult.NotConnected("quit not sent");
        await launch.EndAsync(async token => (quit = await RunAsync(c => c.QuitAsync(token), refreshAfter: false).ConfigureAwait(false)).IsOk, ct)
            .ConfigureAwait(false);
        Forget();
        return quit;
    }

    public void Dispose() => Forget();

    /// <summary>
    ///     The game side to attach to among <paramref name="pids" />: the newest process (one started
    ///     after another is the one the user just launched); a process whose start time cannot be
    ///     read ranks last, ties go to the higher pid. Null when there is none.
    /// </summary>
    internal static int? ChooseNewest(IReadOnlyList<int> pids, Func<int, DateTime?> startTime) =>
        pids.Count == 0 ? null : pids.OrderByDescending(pid => startTime(pid) ?? DateTime.MinValue).ThenByDescending(pid => pid).First();

    /// <summary>Every <c>\\.\pipe\tonelab-&lt;pid&gt;</c> on this machine.</summary>
    internal static IReadOnlyList<int> DiscoverRunningGames()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return [];
        try
        {
            return [.. Directory.EnumerateFiles(@"\\.\pipe\", TonelabProtocol.PipePrefix + "*")
                .Select(path => TonelabProtocol.ProcessIdOf(Path.GetFileName(path)))
                .OfType<int>()];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return [];
        }
    }

    private static DateTime? ProcessStartTime(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.StartTime;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private void Use(int processId)
    {
        lock (_sync)
        {
            if (ProcessId == processId && _client is not null) return;
            _startGaveUp = false;
            if (_bootPid is { } booting && booting != processId) _bootPid = null;
            if (_launch is { } launch && launch.ProcessId != processId) _launch = null;
            CloseInsert();
            _client?.Dispose();
            _client = new TonelabPipeClient(TonelabProtocol.PipeNameFor(processId), _timeouts, _time);
            ProcessId = processId;
            WatchExit(processId);
        }
    }

    /// <summary>
    ///     Watches the attached game for the whole session, not only until it is ready: a game closed
    ///     while Ready lets go of the state, the insert and every route claim at once instead of at the
    ///     next command that finds the pipe gone. Called under <c>_sync</c>.
    /// </summary>
    private void WatchExit(int processId)
    {
        _exitWatch?.Cancel();
        _exitWatch = null;
        if (WaitForExit is not { } wait) return;
        var cts = _exitWatch = new CancellationTokenSource();
        ExitWatch = Task.Run(async () =>
        {
            try
            {
                await wait(processId, cts.Token).ConfigureAwait(false);
                string? bootLog;
                lock (_sync)
                {
                    if (cts.IsCancellationRequested || ProcessId != processId) return;
                    _routeOwners.Clear();
                    // QuitAsync clears the launch and the boot pid first, so a game DotCharter asked to quit never counts as a boot exit.
                    bootLog = _bootPid == processId && _launch is { StartedByApp: true, BootLogPath: { } path } && _launch.ProcessId == processId ? path : null;
                    if (_launch?.ProcessId == processId) _launch = null;
                    if (_bootPid == processId) _bootPid = null;
                    // Closed or crashed mid-session: the reason the preview prints, with Start offered again.
                    if (bootLog is null && CanLaunch) LastLaunchFailure = GameToneLaunchFailure.GameExited;
                    Forget();
                }

                _logger?.Info(AppLogCategory.Audio, $"tonelab: pid {processId} exited; the session lets go of it.");
                if (bootLog is not null) await OnBootExitAsync(processId, bootLog).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                _logger?.Warning(AppLogCategory.Audio, $"tonelab: pid {processId} cannot be watched for its exit.", ex);
                return;
            }

            finally
            {
                lock (_sync)
                {
                    if (ReferenceEquals(_exitWatch, cts)) _exitWatch = null;
                }

                cts.Dispose();
            }
        });
    }

    private async Task WaitForProcessExitAsync(int processId, CancellationToken ct)
    {
        using var process = TryOpenProcess(processId);
        if (process is null) return;   // already gone
        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        try
        {
            _lastExit = (processId, process.ExitCode);
        }
        catch (InvalidOperationException)
        {
            // The exit code of a process this one did not start is not always readable; the log then says "unknown".
            _lastExit = null;
        }
    }

    /// <summary>
    ///     A game DotCharter started exited before its log said ready, and nobody asked it to. The end of tonelab's log is copied into
    ///     DotCharter's log first (the next launch rewrites that file), then the start is tried ONCE more by itself; a second such exit
    ///     gives up with <see cref="GameToneLaunchFailure.ExitedDuringStart" />.
    /// </summary>
    private async Task OnBootExitAsync(int processId, string bootLog)
    {
        var code = ExitCode(processId) is { } known ? known.ToString(System.Globalization.CultureInfo.InvariantCulture) : "unknown";
        _logger?.Warning(AppLogCategory.Audio,
            $"tonelab: pid {processId} exited during its boot (exit code {code}); the end of {bootLog}:\n{TonelabBootGate.Tail(ReadLog(bootLog))}");
        bool retry;
        lock (_sync)
        {
            retry = !_bootExitRetried && LaunchAttempt < MaxAttempts;
            RestartingAfterExit = retry;
            if (!retry) LastLaunchFailure = GameToneLaunchFailure.ExitedDuringStart;
            _bootExitRetried |= retry;
            _retrying |= retry;
            if (retry) LaunchAttempt++;
        }

        if (!retry)
        {
            SetState(TonelabSessionState.Disconnected, announce: true);
            return;
        }

        _logger?.Warning(AppLogCategory.Audio, $"tonelab: starting Rocksmith again by itself, attempt {LaunchAttempt} of {MaxAttempts}.");
        try
        {
            await LaunchAttemptAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            lock (_sync) _retrying = false;
        }
    }

    private static Process? TryOpenProcess(int processId)
    {
        try
        {
            return Process.GetProcessById(processId);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private async Task<TonelabSessionState> RefreshStatusAsync(CancellationToken ct)
    {
        var client = _client;
        if (client is null) return SetState(TonelabSessionState.Disconnected);
        if (_bootPid is { } booting && booting == ProcessId)
        {
            _logger?.Info(AppLogCategory.Audio, $"tonelab: pid {booting} is still booting; status is not asked until its log says ready.");
            SetState(TonelabSessionState.Starting);
            StartReadyPoll();
            return TonelabSessionState.Starting;
        }

        var status = await client.StatusAsync(ct).ConfigureAwait(false);
        lock (_sync)
        {
            if (!ReferenceEquals(_client, client)) return _state;
            LastStatus = status;
            if (!status.Result.IsOk)
            {
                _logger?.Info(AppLogCategory.Audio, $"tonelab: status failed ({status.Result.Outcome} {status.Result.Detail}).");
                if (status.Result.Outcome is TonelabOutcome.NotConnected or TonelabOutcome.Timeout or TonelabOutcome.UnsupportedVersion) Forget();
                return SetState(TonelabSessionState.Disconnected, announce: true);
            }

            if (status.State != TonelabGameState.Ready && _startGaveUp) return SetState(TonelabSessionState.Disconnected, announce: true);
            if (status.State != TonelabGameState.Ready)
            {
                SetState(TonelabSessionState.Starting);
                StartReadyPoll();
                return TonelabSessionState.Starting;
            }

            if (RoutingWanted) OpenInsert(status);
            return SetState(TonelabSessionState.Ready);
        }
    }

    private async Task<TonelabResult> RunAsync(Func<TonelabPipeClient, Task<TonelabResult>> command, bool refreshAfter = true)
    {
        var client = _client;
        if (client is null) return TonelabResult.NotConnected("no tonelab session");
        var result = await command(client).ConfigureAwait(false);
        if (result.Outcome == TonelabOutcome.NotConnected) ForgetIfCurrent(client);
        else if (refreshAfter && _state != TonelabSessionState.Ready && result.IsOk) await RefreshStatusAsync(CancellationToken.None).ConfigureAwait(false);
        return result;
    }

    public void RouteAudio(object owner, bool on)
    {
        bool wanted;
        lock (_sync)
        {
            if (on) _routeOwners.Add(owner);
            else _routeOwners.Remove(owner);
            wanted = _routeOwners.Count > 0;
            if (on) _lease?.Interrupt();
        }

        if (!wanted) CloseInsert();
        else if (_state == TonelabSessionState.Ready && LastStatus is { } status) OpenInsert(status);
    }

    public bool IsRoutingAudio => RoutingWanted;

    public ITonelabAudioLease? TryLeaseAudio()
    {
        lock (_sync)
        {
            if (_routeOwners.Count > 0 || _lease is not null) return null;
            return TonelabPreviewOwnership.TryLease(this, release => _lease = new AudioLease(this, release));
        }
    }

    public async Task<ITonelabAudioLease?> TakeOverAudioAsync(CancellationToken ct = default)
    {
        if (TryLeaseAudio() is { } free) return free;
        lock (_sync)
        {
            if (_lease is not null) return null;
        }

        var paused = await TonelabPausedPreview.PauseAsync(this, ct).ConfigureAwait(false);
        AudioLease lease;
        lock (_sync)
        {
            if (_lease is not null)
            {
                paused.Dispose();
                return null;
            }

            paused.TakeRoute(_routeOwners);
            _routeOwners.Clear();
            _lease = lease = new AudioLease(this, paused.Dispose, paused);
        }

        CloseInsert();
        await paused.KeepGameToneAsync(ct).ConfigureAwait(false);
        _logger?.Info(AppLogCategory.Audio, "tonelab: a live in-game preview is paused for an offline render.");
        return lease;
    }

    // The paused preview's route comes back without interrupting anything: the lease is still held, so the insert opens at its end.
    private void GiveRouteBack(IEnumerable<object> owners)
    {
        lock (_sync)
        {
            foreach (var owner in owners) _routeOwners.Add(owner);
        }
    }

    private void EndLease(AudioLease lease)
    {
        lock (_sync)
        {
            if (!ReferenceEquals(_lease, lease)) return;
            _lease = null;
        }

        // A route claimed during the lease was queued: it opens now.
        if (RoutingWanted && _state == TonelabSessionState.Ready && LastStatus is { } status) OpenInsert(status);
    }

    /// <summary>Whether any owner wants the live input routed through the game.</summary>
    private bool RoutingWanted
    {
        get
        {
            lock (_sync) return _routeOwners.Count > 0;
        }
    }

    private void OpenInsert(TonelabStatus status)
    {
        if (_insert is not { IsSupported: true } insert || insert.IsOpen || ProcessId is not { } pid || Volatile.Read(ref _lease) is not null) return;
        var endpoint = new ExternalInsertEndpoint(TonelabProtocol.SharedMemoryNameFor(pid), status.SampleRate, status.BlockFrames);
        if (!insert.Open(endpoint)) _logger?.Warning(AppLogCategory.Audio, $"tonelab: the audio insert did not open on {endpoint.SharedMemoryName}.");
    }

    private void CloseInsert()
    {
        if (_insert is { IsOpen: true } insert) insert.Close();
    }

    /// <summary>The game is gone (or quit): drop the pipe and the pid, so the next probe looks for a game again.</summary>
    /// <summary>One poll at a time: re-asks <c>status</c> with <see cref="ReadyBackoff" /> until ready, gone or out of steps.</summary>
    private void StartReadyPoll()
    {
        CancellationTokenSource cts;
        lock (_sync)
        {
            if (_readyPoll is not null) return;
            _readyPoll = cts = new CancellationTokenSource();
        }

        ReadyPoll = Task.Run(async () =>
        {
            var retry = false;
            try
            {
                var bootTimedOut = false;
                if (_bootPid is { } bootPid && _launch?.BootLogPath is { } logPath)
                {
                    bootTimedOut = !await TonelabBootGate.WaitForReadyAsync(bootPid, logPath, ReadLog, Delay, Clock, TonelabBootGate.Timeout, _logger, cts.Token)
                        .ConfigureAwait(false);
                    if (bootTimedOut)
                        _logger?.Warning(AppLogCategory.Audio, $"tonelab: the boot log of pid {bootPid} never said ready within {TonelabBootGate.Timeout.TotalSeconds:0} s.");
                    else _logger?.Info(AppLogCategory.Audio, $"tonelab: pid {bootPid} is past its boot; asking status now.");

                    if (_bootPid == bootPid) _bootPid = null;
                }

                foreach (var wait in bootTimedOut ? [] : _launch is { StartedByApp: true } ? LaunchReadyPoll : ReadyBackoff)
                {
                    await Delay(wait, cts.Token).ConfigureAwait(false);
                    cts.Token.ThrowIfCancellationRequested();
                    var client = _client;
                    if (client is null) return;
                    var status = await client.StatusAsync(cts.Token).ConfigureAwait(false);
                    lock (_sync)
                    {
                        if (cts.IsCancellationRequested || !ReferenceEquals(_client, client)) return;
                        LastStatus = status;
                        if (!status.Result.IsOk)
                        {
                            if (status.Result.Outcome is TonelabOutcome.NotConnected or TonelabOutcome.UnsupportedVersion) Forget();
                            SetState(TonelabSessionState.Disconnected, announce: true);
                            return;
                        }

                        if (status.State != TonelabGameState.Ready) continue;
                        if (RoutingWanted) OpenInsert(status);
                        SetState(TonelabSessionState.Ready);
                        return;
                    }
                }

                if (bootTimedOut && _launch is { StartedByApp: true } && LaunchAttempt < MaxAttempts)
                {
                    // The game's boot hung (intermittent, in tonelab's boot path); the finally below frees the poll slot, then it is quit and launched again.
                    retry = true;
                }
                else
                {
                    // The bounded wait is over: say why instead of spinning on "starting"; Reconnect or Start begins a new wait.
                    _logger?.Warning(AppLogCategory.Audio, "tonelab: the game did not become ready within the wait; giving up until Reconnect.");
                    _startGaveUp = true;
                    LastLaunchFailure = GameToneLaunchFailure.StartTimedOut;
                    SetState(TonelabSessionState.Disconnected, announce: true);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                // The session let go of the game (Reconnect, Quit, Dispose) while the poll waited.
            }
            finally
            {
                lock (_sync)
                {
                    if (ReferenceEquals(_readyPoll, cts)) _readyPoll = null;
                }

                cts.Dispose();
            }

            if (retry) await RetryLaunchAsync().ConfigureAwait(false);
        });
    }

    /// <summary>The game's boot hung: quit it and launch again as the next attempt. Nothing is remembered: the start was not the problem.</summary>
    private async Task RetryLaunchAsync()
    {
        if (_launch is null) return;
        _logger?.Warning(AppLogCategory.Audio,
            $"tonelab: attempt {LaunchAttempt} of {MaxAttempts} hung before its ready line; quitting the game and launching attempt {LaunchAttempt + 1}.");
        lock (_sync) _retrying = true;
        try
        {
            await QuitAsync().ConfigureAwait(false);
            LaunchAttempt++;
            await LaunchAttemptAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            lock (_sync) _retrying = false;
        }
    }

    private bool CanRestartGame => Launcher is not null && _launch is { StartedByApp: true };

    /// <summary>Follows one accepted tone until the game plays it, gives up on it, or a newer tone replaces it.</summary>
    private void WatchToneLoad(string key)
    {
        var client = _client;
        if (client is null) return;
        CancellationTokenSource cts;
        lock (_sync)
        {
            _loadWatch?.Cancel();
            _loadWatch = cts = new CancellationTokenSource();
        }

        var loaded = new TaskCompletionSource<TonelabToneLoadState>(TaskCreationOptions.RunContinuationsAsynchronously);
        Volatile.Write(ref _toneLoad, loaded.Task);
        LoadWatch = Task.Run(async () =>
        {
            try
            {
                // The query itself is never cancelled: a command cut off mid-reply would drop the pipe under the next apply.
                var outcome = await TonelabToneLoadReports.WatchAsync(key, _ => QueryToneLoadAsync(client), Delay, Clock, cts.Token)
                    .ConfigureAwait(false);
                if (cts.IsCancellationRequested || !ReferenceEquals(_client, client)) return;
                if (outcome == TonelabToneLoadState.Active) OnToneActive(key);
                else if (outcome != TonelabToneLoadState.Failed)
                    _logger?.Info(AppLogCategory.Audio, $"tonelab: the game does not say whether tone '{key}' loaded (no 'tone state', no log).");
                if (outcome != TonelabToneLoadState.Failed)
                {
                    loaded.TrySetResult(outcome);
                    return;
                }

                // The restart (when one is allowed) is under way before anyone waiting hears of the failure.
                var recovery = OnToneLoadFailedAsync(key);
                loaded.TrySetResult(outcome);
                await recovery.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                // A newer tone, Reconnect or the game going away ended the watch.
            }
            finally
            {
                lock (_sync)
                {
                    if (ReferenceEquals(_loadWatch, cts)) _loadWatch = null;
                }

                loaded.TrySetResult(TonelabToneLoadState.Unknown);
                cts.Dispose();
            }
        });
    }

    /// <summary><c>tone state</c> first; a tonelab without it is asked once, then its log is read instead (a game DotCharter started).</summary>
    private async Task<TonelabToneLoad> QueryToneLoadAsync(TonelabPipeClient client)
    {
        if (!ReferenceEquals(Volatile.Read(ref _noToneStateOn), client))
        {
            var reply = await client.ToneStateAsync(CancellationToken.None).ConfigureAwait(false);
            if (reply.IsOk) return TonelabToneLoadReports.ParseReply(reply);
            if (reply.Outcome == TonelabOutcome.NotConnected) ForgetIfCurrent(client);
            if (reply.ErrorCode != "unknown-command") return TonelabToneLoad.Unknown;
            Volatile.Write(ref _noToneStateOn, client);
            _logger?.Info(AppLogCategory.Audio, "tonelab: this game side has no 'tone state'; reading tonelab.log for tone loads instead.");
        }

        return _launch?.BootLogPath is { } log && ProcessId is { } pid ? TonelabToneLoadReports.FromLog(ReadLog(log), pid) : TonelabToneLoad.Unknown;
    }

    private void OnToneActive(string key)
    {
        if (!ToneLoadFailed) return;
        ToneLoadFailed = false;
        _logger?.Info(AppLogCategory.Audio, $"tonelab: the game plays tone '{key}' again; the failed load is cleared.");
        SetState(_state, announce: true);
    }

    private async Task OnToneLoadFailedAsync(string key)
    {
        ToneLoadFailed = true;
        _logger?.Warning(AppLogCategory.Audio,
            $"tonelab: Rocksmith did not load tone '{key}' within {TonelabToneLoadReports.LoadTimeout.TotalSeconds:0} s; the game plays its fallback tone.");
        SetState(_state, announce: true);
        await RecoverToneLoadAsync(manual: false).ConfigureAwait(false);
    }

    /// <summary>
    ///     Quits the game DotCharter started and starts it again, the way the boot retry does. Automatic: at most once per
    ///     <see cref="RecoveryInterval" /> and never while the game window has the focus. Reconnect (<paramref name="manual" />) always.
    /// </summary>
    private Task<TonelabSessionState> RecoverToneLoadAsync(bool manual)
    {
        string? skip = null;
        lock (_sync)
        {
            if (_recoveryPhase != 0 || _retrying) skip = "a restart is already running";
            else if (!CanRestartGame) skip = "the game was not started by DotCharter; restart Rocksmith, then Reconnect";
            else if (!manual && _lastRecovery is { } last && Clock() - last < RecoveryInterval) skip = $"the last restart was under {RecoveryInterval.TotalMinutes:0} minutes ago";
            else if (!manual && ProcessId is { } pid && IsGameForeground(pid)) skip = "the game window has the focus";

            if (skip is null)
            {
                _lastRecovery = Clock();
                LoadRecoveries++;
                _recoveryPhase = 1;
                _retrying = true;
            }
        }

        if (skip is not null)
        {
            _logger?.Info(AppLogCategory.Audio, $"tonelab: no restart for the failed tone load: {skip}.");
            return Task.FromResult(_state);
        }

        _logger?.Warning(AppLogCategory.Audio,
            $"tonelab: restarting the game to recover the tone load ({(manual ? "Reconnect" : "automatic")}, recovery {LoadRecoveries}).");
        SetState(_state, announce: true);
        var restart = RestartForToneLoadAsync();
        Recovery = restart;
        return restart;
    }

    private async Task<TonelabSessionState> RestartForToneLoadAsync()
    {
        try
        {
            await QuitAsync().ConfigureAwait(false);
            LaunchAttempt = 1;
            _bootExitRetried = false;
            RestartingAfterExit = false;
            Volatile.Write(ref _recoveryPhase, 2);
            return await LaunchAttemptAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.Warning(AppLogCategory.Audio, "tonelab: restarting the game for the failed tone load threw.", ex);
            Volatile.Write(ref _recoveryPhase, 0);
            return SetState(TonelabSessionState.Disconnected, announce: true);
        }
        finally
        {
            lock (_sync) _retrying = false;
        }
    }

    /// <summary>
    ///     Forgets the game only while <paramref name="client" /> is still the session's: a command on a client
    ///     that Reconnect or an attach already replaced must not tear down the replacement and its insert.
    /// </summary>
    private void ForgetIfCurrent(TonelabPipeClient client)
    {
        lock (_sync)
        {
            if (ReferenceEquals(_client, client)) Forget();
        }
    }

    private void Forget()
    {
        lock (_sync)
        {
            // Free the poll slot now, not when the cancelled poll gets round to it: a start right after (the boot-exit retry) polls anew.
            _readyPoll?.Cancel();
            _readyPoll = null;
            _exitWatch?.Cancel();
            _exitWatch = null;
            _loadWatch?.Cancel();
            _loadWatch = null;
            // The game the failure was about is gone, unless a recovery is restarting it: then the next active tone clears it.
            if (_recoveryPhase == 0) ToneLoadFailed = false;
            CloseInsert();
            _client?.Dispose();
            _client = null;
            ProcessId = null;
        }

        SetState(TonelabSessionState.Disconnected);
    }

    private TonelabSessionState SetState(TonelabSessionState state, bool announce = false)
    {
        // A recovery ends when the restarted game is ready, or when its launch failed.
        if (_recoveryPhase == 2 && state != TonelabSessionState.Starting) Volatile.Write(ref _recoveryPhase, 0);
        if (_state == state && !announce) return state;
        _state = state;
        _logger?.Info(AppLogCategory.Audio, $"tonelab: session {state}.");
        StateChanged?.Invoke(this, EventArgs.Empty);
        return state;
    }

    /// <summary>The offline render's hold on the game's exchange; a route claim while it is held marks it interrupted.</summary>
    private sealed class AudioLease : ITonelabAudioLease
    {
        private readonly TonelabSession _owner;
        private readonly Action _release;
        private readonly long _previewRevision;

        private readonly TonelabPausedPreview? _paused;

        public AudioLease(TonelabSession owner, Action release, TonelabPausedPreview? paused = null)
        {
            _owner = owner;
            _release = release;
            _paused = paused;
            _previewRevision = TonelabPreviewOwnership.RevisionFor(owner);
        }

        public async Task ResumeAsync()
        {
            if (_paused is null) return;
            await _paused.ResumeAsync(_owner.ApplyToneFileAsync, _owner._logger).ConfigureAwait(false);
            _owner.GiveRouteBack(_paused.Owners);
        }
        private int _interrupted;
        private int _ended;

        public bool Interrupted => Volatile.Read(ref _interrupted) != 0 ||
            _previewRevision != TonelabPreviewOwnership.RevisionFor(_owner);

        public void Interrupt() => Volatile.Write(ref _interrupted, 1);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _ended, 1) != 0) return;
            try
            {
                _owner.EndLease(this);
            }
            finally
            {
                _release();
            }
        }
    }
}

/// <summary>A hold on the game's audio exchange for an offline render (<see cref="ITonelabSession.TryLeaseAudio" />).</summary>
public interface ITonelabAudioLease : IDisposable
{
    /// <summary>A live preview claimed the route while the lease was held: what was rendered may have heard its tone.</summary>
    bool Interrupted { get; }

    /// <summary>
    ///     After the render's own restore and before disposal: a live preview the lease paused
    ///     (<see cref="ITonelabSession.TakeOverAudioAsync" />) gets its tone sent again and its route back. Nothing otherwise.
    /// </summary>
    Task ResumeAsync() => Task.CompletedTask;
}
