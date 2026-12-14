// LivePlayRun: one judged Live Play run from start to stop - the session options, the practice profile, the take and replay, the speed ladder's restore and the results report.

using DotCharter.Services.Audio.LivePlay.Replays;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.State;

namespace DotCharter.Services.Audio.LivePlay;

/// <summary>What the player chose for the run that is starting (read on the UI thread).</summary>
/// <param name="HitWindow">The hit-window preset.</param>
/// <param name="DynamicDifficulty">Dynamic difficulty on, for a chart that can level.</param>
/// <param name="SpeedLadder">The speed ladder drives the transport.</param>
/// <param name="TransposeSemitones">The tuning-match transpose the song plays at.</param>
public sealed record LivePlayRunRequest(LiveHitWindowPreset HitWindow, bool DynamicDifficulty, bool SpeedLadder,
    int TransposeSemitones);

/// <summary>Why a run did not start.</summary>
public enum LivePlayRunRefusal
{
    None,
    NoChart,
    NoInput
}

/// <summary>
///     Starts and stops one judged run: builds the session options from the request and the
///     config, loads and records the practice profile, opens and closes the take and replay,
///     restores the speed the ladder took over, and builds the results report. The worker
///     tick (<see cref="LivePlayTickWorker" />) judges in between.
///     <para>
///     THREADING. <see cref="Start" /> and <see cref="Stop" /> run with the session gate held.
///     The UI-facing results leave through the two callbacks and the returned report;
///     the view model applies them.
///     </para>
/// </summary>
public sealed class LivePlayRun
{
    private readonly IAudioPlaybackService _audio;
    private readonly ProjectState _projectState;
    private readonly IAppLogger _logger;
    private readonly IConfigurationService _configService;
    private readonly IPracticeProfileService _profiles;
    private readonly IChordNamingPolicy _chordNaming;
    private readonly ILiveRunSession _session;
    private readonly LivePlayTickWorker _worker;
    private readonly LiveLatencyCalibrator _calibrator;
    private readonly ILiveRunMeters _meters;
    private readonly ILiveRunArchive _archive;
    private readonly LivePlayProfileRecorder _profileRecorder;
    private readonly Action<double> _requestSpeed;
    private readonly Action<PracticeArrangementProfile> _profileChanged;

    /// <summary>Computed 1–10 rating of the chart this session plays
    /// (<see cref="ChartDifficultyEstimator"/>), captured at Start and
    /// stamped onto the practice profile when the run records.</summary>
    private double? _chartDifficulty;

    private PracticeRunIdentity _runIdentity;
    private double _speedBeforeSession = 1.0;

    /// <summary>The session-start ladder setting controls speed restoration at Stop.</summary>
    private bool _sessionHadLadder;

    // What a dynamic-difficulty run judges, for the highway's composite; null when off.
    private Arrangement? _judgedArrangement;
    private IList<BeatMarker> _judgedBeats = [];

    public LivePlayRun(IAudioPlaybackService audio, ProjectState projectState, IAppLogger logger,
        IConfigurationService configService, IPracticeProfileService profiles, IChordNamingPolicy chordNaming,
        object gate, ILiveRunSession session, LivePlayTickWorker worker, LiveLatencyCalibrator calibrator,
        ILiveRunMeters meters, ILiveRunArchive archive, Action<double> requestSpeed,
        Action<PracticeArrangementProfile> profileChanged)
    {
        _audio = audio;
        _projectState = projectState;
        _logger = logger;
        _configService = configService;
        _profiles = profiles;
        _chordNaming = chordNaming;
        _session = session;
        _worker = worker;
        _calibrator = calibrator;
        _meters = meters;
        _archive = archive;
        _requestSpeed = requestSpeed;
        _profileChanged = profileChanged;
        _profileRecorder = new LivePlayProfileRecorder(profiles, projectState);
        meters.BindSession(gate, () => session.IsActive ? projectState.CurrentTimeMs : null);
    }

    /// <summary>The run started its unseen phrases from the player's history.</summary>
    public bool IsStartingFromHistory { get; private set; }

    /// <summary>How far up each ladder the run started, 0–100 (%).</summary>
    public int HistoryStartPercent { get; private set; }

    /// <summary>Session start under the gate. <paramref name="ensureAnalyzer" /> creates the
    /// analyzer and starts the worker, or reports why it cannot.</summary>
    public LivePlayRunRefusal Start(LivePlayRunRequest request, Func<bool> ensureAnalyzer)
    {
        _worker.ResetRunClock();

        var arrangement = _projectState.ActiveArrangement;
        var level = _projectState.ActiveLevel;
        if (arrangement == null || level == null || _projectState.Beats.Count == 0) return LivePlayRunRefusal.NoChart;

        if (!ensureAnalyzer()) return LivePlayRunRefusal.NoInput;

        var config = _configService.LoadAppConfig();
        // Per-device when auto-calibration has learned one for this exact setup,
        // otherwise the loopback-measured baseline.
        _calibrator.UseOffsetForRun();

        // Detection v8: build the CQT verifier when the mode is on; its Verify
        // delegate becomes the matcher's evidence source (pitched sounds).
        var cqtVerifier = _worker.UseCqtVerifier(config.LivePlayUseCqtVerifier, request.HitWindow,
            LivePlaySessionOptions.ParseChordStrictness(config.LivePlayChordStrictness), arrangement.CentOffset);

        // Profile first: its persisted per-phrase mastery seeds the dynamic
        // difficulty ladder so sessions resume where the player left off.
        var storedProfile = LoadProfile(arrangement);
        // A song with no ladder history of its own starts where the player usually plays.
        var startingDepth = request.DynamicDifficulty && storedProfile.PhraseMastery.Count == 0
            ? PlayerLadderDepth.From(_profiles.GetAll().Values)
            : null;

        // 0.20 difficulty wiring: rate the loaded chart once per session
        // start (pure O(sounds) pass over the hardest level) so the practice
        // store can stamp it when the run records — song select sorts by it.
        _chartDifficulty = ChartDifficultyEstimator.Estimate(arrangement, _projectState.Beats);

        // The per-technique switches; none on = no contour judge at all.
        var judgedTechniques = TechniqueContourJudge.Switched(
            config.LivePlayJudgeBends, config.LivePlayJudgeSlides, config.LivePlayJudgeVibrato);
        var options = new LivePlaySessionOptions
        {
            HitWindow = request.HitWindow,
            ChordStrictness = LivePlaySessionOptions.ParseChordStrictness(config.LivePlayChordStrictness),
            StringAwareVerification = config.LivePlayStringAware,
            TransposeSemitones = request.TransposeSemitones,
            ChartVerify = cqtVerifier is { } cv ? cv.Verify : null,
            ChartVerifyEarly = cqtVerifier is { } cve ? cve.VerifyEarly : null,
            JudgeContour = judgedTechniques != ContourTechniques.None && cqtVerifier is { } cvt
                ? cvt.JudgeTechnique
                : null,
            JudgedTechniques = judgedTechniques,
            // The toggle's own answer: never on for a chart with nothing to level.
            DynamicDifficulty = request.DynamicDifficulty,
            InitialPhraseLevels = request.DynamicDifficulty && storedProfile.PhraseMastery.Count > 0
                ? storedProfile.PhraseMastery.ToDictionary(kv => kv.Key, kv => kv.Value.Level)
                : null,
            StartingDepth = startingDepth,
            CountInBeats = Math.Clamp(config.LivePlayCountInBeats, 0, 16),
            Ladder = request.SpeedLadder
                ? new SpeedLadder
                {
                    StartSpeed = Math.Clamp(config.LivePlaySpeedLadderStartPercent, 25, 100) / 100.0,
                    StepUp = Math.Clamp(config.LivePlaySpeedLadderStepPercent, 1, 25) / 100.0,
                    StepDown = Math.Clamp(config.LivePlaySpeedLadderStepPercent, 1, 25) / 100.0
                }
                : null
        };

        _sessionHadLadder = options.Ladder != null;
        // A one-level chart rides a ladder generated for this run; the chart is untouched.
        var judged = request.DynamicDifficulty ? DynamicDifficultyLadder.For(_chordNaming, arrangement, _projectState) : arrangement;
        _session.Start(judged, level, _projectState.Beats, options);
        _judgedArrangement = request.DynamicDifficulty ? judged : null;
        _judgedBeats = _projectState.Beats;
        HistoryStartPercent = startingDepth is { } depth ? (int)Math.Round(depth * 100) : 0;
        IsStartingFromHistory = startingDepth != null && _session.Difficulty != null;
        PublishGameplayLevel();
        _session.SyncTo(_projectState.CurrentTimeMs);
        // Opt-in take recorder: tee the dry input capture of this run to disk.
        _worker.BeginRun(_archive.TryStartTake(_worker.SampleRate), arrangement.CentOffset);
        _meters.BeginRun(); // a new run may fail on its own account

        _speedBeforeSession = _audio.PlaybackSpeed;
        if (_session.Ladder is { } ladder) _requestSpeed(ladder.CurrentSpeed);

        _logger.Info(AppLogCategory.Audio,
            $"Live Play started. Arrangement='{arrangement.Name}', expected sounds={_session.Matcher!.Expected.Count}, " +
            $"sections={_session.Sections.Count}, sr={_worker.SampleRate}, hitWindow={options.HitWindow}, " +
            $"ladder={(options.Ladder != null ? options.Ladder.StartSpeed.ToString("0.00") : "off")}, dd={options.DynamicDifficulty}, transpose={options.TransposeSemitones}.");
        return LivePlayRunRefusal.None;
    }

    /// <summary>"Start at 0": this run's ladder starts over at the bottom. Caller holds the gate.</summary>
    public bool StartLadderAtBottom()
    {
        if (!_session.StartLadderOverAtBottom(_projectState.CurrentTimeMs)) return false;
        PublishGameplayLevel();
        IsStartingFromHistory = false;
        return true;
    }

    /// <summary>Publishes what the highway draws for this run: the composite of the judged levels
    /// while dynamic difficulty runs, else nothing (the editor's level). Called at run start and on
    /// a phrase level change, on whichever thread drives the session; the result is swapped in whole.</summary>
    public void PublishGameplayLevel() =>
        _projectState.GameplayLevel = _judgedArrangement is { } judged && _session.Difficulty is { } difficulty
            ? DynamicDifficultyComposite.Build(judged, _judgedBeats, difficulty.LevelFor)
            : null;

    /// <summary>Session stop under the gate. Returns the results-screen report
    /// (null when no session was active) for the caller to publish outside it.</summary>
    public LivePlaySessionReport? Stop()
    {
        _worker.ResetRunClock();
        LivePlaySessionReport? report = null;

        // Detach the take tee before the session tears down so no further
        // pump ticks write into it; finalized asynchronously below.
        var takeRecorder = _worker.DetachTake();

        IsStartingFromHistory = false;
        if (_session.IsActive)
        {
            // Section snapshot BEFORE _session.Stop() — a later Start() resets
            // the per-section counters in place.
            var sections = _session.Sections
                .Select(s => new SectionResult(s.Name, s.StartMs, s.EndMs, s.SoundCount, s.Hits, s.Misses,
                    s.StartBar, s.EndBar))
                .ToArray();
            // v0.32 run replay: the matcher's judged sounds ARE the replay —
            // snapshot the references BEFORE Stop for the same reason.
            var replaySounds = _archive.KeepsReplays ? _session.Matcher?.Expected.ToArray() : null;
            // The run's REAL speed: the ladder's when one drove the transport,
            // else the ordinary speed slider. Read before the ladder-restore
            // below puts _speedBeforeSession back.
            var result = _session.Stop(_audio.PlaybackSpeed);
            // The highway goes back to the editor's level with the run.
            _judgedArrangement = null;
            _projectState.GameplayLevel = null;
            _logger.Info(AppLogCategory.Audio,
                $"Live Play stopped. Score={result.Score}, hits={result.Hits}, misses={result.Misses}, " +
                $"best streak={result.BestStreak}, accuracy={result.Accuracy:P1}, speed={result.SpeedPercent:0}%.");
            var beforeProfile = _profiles.GetProfile(_profileRecorder.SongKey, _profileRecorder.ArrangementKey, _runIdentity);
            var before = PracticeBests.From(beforeProfile);
            // Captured BEFORE recording: a genuine first attempt vs. a repeat.
            var hadPriorRun = beforeProfile.Sessions.Count > 0;
            var recorded = RecordSession(result, sections);
            var after = PracticeBests.From(_profiles.GetProfile(_profileRecorder.SongKey, _profileRecorder.ArrangementKey, _runIdentity));
            if (_sessionHadLadder) _requestSpeed(_speedBeforeSession);
            // Built from the same section snapshot, so the per-section bias lines up
            // with the section rows the results screen already shows.
            var timing = _worker.BuildTimingReport(sections);
            // Opt-in: refine this device's judging offset from the run's residual bias.
            _calibrator.AutoCalibrateFromRun(timing, result.SpeedPercent / 100.0);
            report = new LivePlaySessionReport(result, before, after, recorded,
                _profileRecorder.SongKey, _profileRecorder.ArrangementKey, sections, hadPriorRun, timing, _session.LastTechniqueTallies);
            // Take recorder: finalize off-thread (WAV close + optional Opus
            // encode), attach to the just-recorded session, sweep orphans.
            if (takeRecorder != null)
            {
                _archive.FinalizeTakeAsync(takeRecorder, recorded, _profileRecorder.SongKey, _profileRecorder.ArrangementKey, _runIdentity);
                takeRecorder = null;
            }

            // Run replay (v0.32): projected UNDER the gate (pure, the sounds
            // may be reset by a later Start), persisted + attached off-thread
            // — never disk I/O under the session gate. Recorded runs only.
            if (recorded && replaySounds != null)
            {
                _archive.SaveReplayAsync(RunReplayCapture.FromExpected(
                    replaySounds, _profileRecorder.SongKey, _profileRecorder.ArrangementKey,
                    result.SpeedPercent, result.Score, DateTime.UtcNow), _runIdentity);
            }
        }

        // Session never became active (or nothing judged): close the file;
        // the unattached take is swept by the next cleanup pass.
        if (takeRecorder != null)
            _archive.FinalizeTakeAsync(takeRecorder, attach: false, string.Empty, string.Empty, _runIdentity);

        _worker.EndRun();
        _meters.DisarmRockMeter(); // stakes end with the run, on every exit path
        _meters.DisarmCrowdMeter(); // the crowd HUD ends with the run too
        return report;
    }

    // ---- practice profile ----------------------------------------------------
    // The keys, the load and the record are LivePlayProfileRecorder; the run
    // identity stays here, and the bests leave through the profile callback.

    private PracticeArrangementProfile LoadProfile(Arrangement arrangement)
    {
        _runIdentity = _archive.BeginRun();
        var profile = _profileRecorder.Load(arrangement, _runIdentity);
        _profileChanged(profile);
        return profile;
    }

    private bool RecordSession(LivePlaySessionResult result, IReadOnlyList<SectionResult>? sections = null)
    {
        if (_profileRecorder.Record(result, sections, _session.LastPhraseOutcomes, _session.LastTechniqueTallies,
                _chartDifficulty, _meters.RunFailed, _runIdentity) is not { } profile)
        {
            return false;
        }

        _profileChanged(profile);
        return true;
    }
}
