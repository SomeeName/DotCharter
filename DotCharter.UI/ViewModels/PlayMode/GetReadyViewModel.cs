using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Core.Graphics;
using DotCharter.Presentation.Shared;
using DotCharter.Services.Audio.LivePlay;
using DotCharter.Services.Audio.StemSeparation;
using DotCharter.Services.Gameplay.Scoring;
using DotCharter.Services.Gameplay.Stats;
using DotCharter.Services.Infrastructure.Input;
using DotCharter.UI.Input;
using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.UI.ViewModels.PlayMode;

/// <summary>The services Get Ready reads its figures from and writes the player's picks to.</summary>
public sealed record GetReadyServices(
    ILocalizationService Localization,
    IConfigurationService Config,
    ProjectState ProjectState,
    IGameplayStatsService Stats,
    IAudioPlaybackService Audio);

/// <summary>The Get Ready screen's own child view models, built by Play Mode and shared with it.</summary>
public sealed record GetReadyParts(
    PlaySongTonesViewModel Tones,
    DropTunerViewModel DropTuner,
    TuningMatchViewModel TuningMatch,
    GuidedTuningCheckViewModel GuidedTuning,
    RunBackingMix BackingMix);

/// <summary>What Get Ready asks of the rest of Play Mode.</summary>
/// <param name="Streak">The live session's streak for the dynamic mix (null without Live Play).</param>
/// <param name="SampleInputLevel">One tick of the settings modal's input meter.</param>
/// <param name="StartCountdown">The run start's countdown, after the tuning check.</param>
/// <param name="KeysFree">No overlay is over the screen, so its keys are Get Ready's.</param>
/// <param name="RailPick">The path the song library's detail rail has picked, if any.</param>
public sealed record GetReadyHooks(Func<int>? Streak, Action SampleInputLevel, Action StartCountdown, Func<bool> KeysFree,
    Func<string?> RailPick);

/// <summary>
///     The run's SETUP and the "Get Ready" screen (§6.6) that shows it: the
///     <c>Flow*</c> state a picked song produces (title, tuning, paths), the
///     tuning check and drop tuner, the backing-track stem mutes and dynamic mix,
///     practice speed and scroll speed, rebuilt to <c>Get Ready.dc.html</c> on the
///     Fire layer. It is built from the <see cref="RunRequest" /> the front door
///     hands over, and the run start reads the player's picks back from it.
///     <para><b>Every value here is wired to something real.</b> Where the mockup
///     drew a figure the app could not produce, the backing was BUILT rather than
///     faked — the per-arrangement note count is counted off the loaded chart, the
///     per-path personal best comes from the practice store's own per-arrangement
///     profile (through the key <c>LivePlayViewModel</c> writes it under), the tone
///     chips are the tones that really converted, and the stem-separation estimate
///     is what separation really cost on THIS machine. The one figure with no
///     honest source before its first measurement — that estimate — is HIDDEN
///     rather than guessed.</para>
/// </summary>
public sealed partial class GetReadyViewModel : ObservableObject
{
    private readonly ILocalizationService _localization;
    private readonly IConfigurationService _config;
    private readonly ProjectState _projectState;
    private readonly IGameplayStatsService _stats;
    private readonly IAudioPlaybackService _audio;
    private readonly StemMixerViewModel? _stemMixer;
    private readonly RunBackingMix _backingMix;
    private readonly PlayModeNavigator _navigator;
    private readonly Func<int>? _streak;
    private readonly Action _sampleInputLevel;
    private readonly Action _startCountdown;
    private readonly Func<bool> _keysFree;
    private readonly Func<string?> _railPick;
    private readonly GetReadyKeyRouter _getReadyKeys;

    // Tuning-match transpose: the shift the guided check is aimed at.
    private int _guidedTuningTranspose;

    public GetReadyViewModel(GetReadyServices services, GetReadyParts parts, PlayModeNavigator navigator,
        StemMixerViewModel? stemMixer, GetReadyHooks hooks)
    {
        _localization = services.Localization;
        _config = services.Config;
        _projectState = services.ProjectState;
        _stats = services.Stats;
        _audio = services.Audio;
        _tones = parts.Tones;
        _dropTuner = parts.DropTuner;
        _tuningMatch = parts.TuningMatch;
        _guidedTuning = parts.GuidedTuning;
        _backingMix = parts.BackingMix;
        _navigator = navigator;
        _stemMixer = stemMixer;
        _streak = hooks.Streak;
        _sampleInputLevel = hooks.SampleInputLevel;
        _startCountdown = hooks.StartCountdown;
        _keysFree = hooks.KeysFree;
        _railPick = hooks.RailPick;
        _tuningMatch.Changed += OnTuningMatchChanged;
        _dropTuner.Changed += OnDropTunerChanged;
        _getReadyKeys = new GetReadyKeyRouter(() => CanHandleGetReadyKeys, ConfirmTuningCommand, OpenTunerCommand);
    }

    private readonly PlaySongTonesViewModel _tones;
    private readonly DropTunerViewModel _dropTuner;
    private readonly TuningMatchViewModel _tuningMatch;
    private readonly GuidedTuningCheckViewModel _guidedTuning;

    /// <summary>The song the run plays, as the front door handed it over.</summary>
    public PlaySongItem? FlowSong => _flowSong;

    // ---- Gameplay flow -------------------------------------------------------

    [ObservableProperty] private string _flowSongTitle = "";

    /// <summary>"Erwartete Stimmung" on the pre-play screen: the common-tuning NAME
    /// when recognised, else the raw note letters. The raw letters are always in
    /// <see cref="FlowTuningNotes"/> for the tooltip.</summary>
    [ObservableProperty] private string _flowTuning = "";

    /// <summary>Raw per-string note letters of the expected tuning — the always-on
    /// tooltip for <see cref="FlowTuning"/> (and unchanged when the name is unknown).</summary>
    [ObservableProperty] private string _flowTuningNotes = "";
    [ObservableProperty] private string _flowArrangement = "";
    [ObservableProperty] private string _flowError = "";

    private PlaySongItem? _flowSong;

    // ---- Pre-play setup: path, tuning, drop tuner, backing track ------------

    public ObservableCollection<ArrangementOption> FlowArrangements { get; } = [];

    [ObservableProperty] private ArrangementOption? _selectedFlowArrangement;

    /// <summary>Green badge: this tuning was confirmed on a previous run and
    /// the player opted out of re-checking (config AlwaysAskTuning).</summary>
    [ObservableProperty] private bool _isTuningVerified;

    [ObservableProperty] private bool _hasStems;
    [ObservableProperty] private bool _muteMyInstrument;

    partial void OnMuteMyInstrumentChanged(bool value)
    {
        var config = _config.LoadAppConfig();
        if (config.GameplayMuteMyInstrument == value) return;
        config.GameplayMuteMyInstrument = value;
        _config.SaveAppConfig(config);
    }

    /// <summary>Dynamic backing mix (0.21): duck-on-miss / swell-on-streak of the
    /// player's stem. Standing preference, persisted like <see cref="MuteMyInstrument"/>.</summary>
    [ObservableProperty] private bool _dynamicStemMix;

    partial void OnDynamicStemMixChanged(bool value)
    {
        var config = _config.LoadAppConfig();
        if (config.GameplayDynamicStemMix != value)
        {
            config.GameplayDynamicStemMix = value;
            _config.SaveAppConfig(config);
        }

        // Toggling mid-run (from the gameplay-settings overlay while paused/playing)
        // takes effect immediately: off restores the stem, on re-arms if playing.
        if (!value) _backingMix.StopDuck();
        else if (_navigator.CurrentScreen == PlayModeScreen.Playing) StartStemDuck();
    }

    /// <summary>Arms the dynamic-mix follower for the current run; the rules are
    /// <see cref="RunBackingMix.StartDuck" />'s.</summary>
    public void StartStemDuck() => _backingMix.StartDuck(DynamicStemMix, MuteMyInstrument,
        SelectedFlowArrangement?.Arrangement, _streak);

    /// <summary>
    ///     Practice speed for the run: 100 = full speed, down to 50 %. Applied to
    ///     the transport by <c>BeginGameplay</c>, and live by
    ///     <c>PlayModeSettingsViewModel.ApplyGameplaySettingsToLiveRun</c> when the gameplay-settings
    ///     overlay changes it MID-RUN (the overlay opens from the pause menu
    ///     precisely so the song can be slowed where it is hard). The transport's
    ///     pre-run speed is restored by <see cref="Presentation.Screens.PlayMode.RunSideEffects.Restore" />.
    ///     <para>
    ///         <b>The property itself belongs to the PLAYER and is not restored.</b>
    ///         Nothing but the player writes it: the two run-scoped overrides
    ///         (the smart-practice drill and the LAN host's speed) do not exist,
    ///         so there is no stash-and-restore.
    ///     </para>
    /// </summary>
    [ObservableProperty] private int _practiceSpeedPercent = 100;

    /// <summary>Selectable practice speeds for the pre-play picker.</summary>
    public IReadOnlyList<int> SpeedOptions { get; } = new[] { 100, 90, 80, 70, 60, 50 };

    /// <summary>
    ///     Highway scroll speed for THIS playthrough. Seeded on the pre-song card
    ///     from whatever the song would use anyway (the chart's own value, or the
    ///     global override, or Rocksmith's 1.3), so the player is shown the real
    ///     number and can simply type over it. Rocksmith units — LOWER IS FASTER.
    ///     Applied at gameplay start and restored on run end; it never touches
    ///     AppConfig, which is what makes it per-playthrough.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RunVisibleSecondsLabel))]
    private double _runScrollSpeed = HighwaySpeedPolicy.DefaultScrollSpeed;

    /// <summary>True when the loaded chart carried its own scroll speed, so the
    /// card can say whose number the player is looking at.</summary>
    [ObservableProperty] private bool _runScrollSpeedIsFromChart;

    /// <summary>The only figure that means anything to a player: how many seconds
    /// of chart the board will hold at this speed. Scroll speed being inverted
    /// (lower = faster) is exactly why this is shown.</summary>
    public string RunVisibleSecondsLabel =>
        (HighwaySpeedPolicy.HorizonMs((float)RunScrollSpeed, (float)_projectState.HighwayDrawDistanceZ) / 1000f)
        .ToString("0.0") + " s";

    /// <summary>Raised by "separate stems" on the pre-play screen; the shell
    /// owns the (long-running) separation command.</summary>
    public event Action? StemSeparationRequested;

    [RelayCommand]
    private void RequestStemSeparation() => StemSeparationRequested?.Invoke();

    partial void OnSelectedFlowArrangementChanged(ArrangementOption? value)
    {
        if (value == null) return;
        _projectState.ActiveArrangement = value.Arrangement;
        FlowArrangement = value.Name;
        FlowTuning = value.TuningDisplayLabel; // resolved name (falls back to raw notes)
        FlowTuningNotes = value.TuningLabel;   // raw letters for the tooltip
        RefreshTuningState(value);
        _tones.Refresh(); // tones are per-arrangement
        SeedRunScrollSpeed();     // so is scroll speed
        RefreshGetReadyForArrangement(value); // and so are the best + the tuning lockup
        // Retarget the guided check when the player switches path on the screen —
        // a bass and a lead check different strings.
        if (_navigator.IsTuningCheckScreen) BeginGuidedTuning();
    }

    /// <summary>Does this loaded arrangement answer to the path label the song
    /// library's detail rail was showing? Pure and case-insensitive; a null or
    /// empty pick never matches, so the caller falls through to its own
    /// default.</summary>
    internal static bool MatchesRailPick(ArrangementOption option, string? label)
        => !string.IsNullOrWhiteSpace(label) &&
           (string.Equals(option.Name, label, StringComparison.CurrentCultureIgnoreCase) ||
            string.Equals(option.TypeLabel, label, StringComparison.CurrentCultureIgnoreCase));

    private void RefreshTuningState(ArrangementOption option)
    {
        var config = _config.LoadAppConfig();
        IsTuningVerified = !config.AlwaysAskTuning &&
                           option.TuningLabel == config.LastVerifiedTuning;
    }

    /// <summary>Internal rather than private so a test can put the pre-play
    /// screen into the state a real song load produces, without a library, a
    /// psarc and an audio device.</summary>
    internal void PreparePrePlay()
    {
        FlowArrangements.Clear();
        var project = _projectState.ActiveProject;
        if (project != null)
        {
            // Named before they are added: a row reads DisplayName once, when it binds.
            var options = project.Arrangements.Where(a => a.Levels.Count > 0)
                .Select(arr => new ArrangementOption(arr, _localization)).ToList();
            ArrangementOption.AssignDisplayNames(options);
            foreach (var option in options) FlowArrangements.Add(ApplyArrangementBest(option));
        }

        // The library rail's arrangement pick is a real decision, so it wins
        // here: choosing "Bass" on the detail rail is choosing the path the run
        // opens on. Falls through to the active/first arrangement when the rail
        // was never used or the label does not resolve (an own chart's paths are
        // named by the project, not by a Rocksmith route mask).
        SelectedFlowArrangement =
            FlowArrangements.FirstOrDefault(o => MatchesRailPick(o, _railPick()))
            ?? FlowArrangements.FirstOrDefault(o => ReferenceEquals(o.Arrangement, _projectState.ActiveArrangement))
            ?? FlowArrangements.FirstOrDefault();

        HasStems = _stemMixer?.HasStems == true;
        // Remembered across runs — it is a standing preference ("I always want to hear
        // the band, not the recorded guitarist"), not a per-song decision. It was
        // being reset to false on every pre-play, so it could never be remembered.
        var config = _config.LoadAppConfig();
        MuteMyInstrument = config.GameplayMuteMyInstrument;
        DynamicStemMix = config.GameplayDynamicStemMix;
        // Per SONG: the drop tuner is a decision about this song's tuning.
        _dropTuner.LoadSong(_flowSong?.SongIdentity);
        SeedRunScrollSpeed();
        _tones.LoadSongPreference();
        _tones.Refresh();
        RefreshGetReadySongFacts();
        RefreshGetReadyForArrangement(SelectedFlowArrangement);
    }

    /// <summary>
    ///     Shows the player the speed this song would actually play at — resolved
    ///     exactly as the run will resolve it — so the pre-song box is pre-filled
    ///     with the truth and typing over it is an override rather than a guess.
    /// </summary>
    private void SeedRunScrollSpeed()
    {
        var config = _config.LoadAppConfig();
        var chartValue = SelectedFlowArrangement?.Arrangement.ScrollSpeed;

        RunScrollSpeedIsFromChart = chartValue.HasValue;
        RunScrollSpeed = HighwaySpeedPolicy.ResolveScrollSpeed(
            perRun: null,
            globalOverride: config.HighwayScrollSpeedOverrideEnabled
                ? (float)config.HighwayScrollSpeed
                : null,
            chartValue: (float?)chartValue);
    }

    /// <summary>Called by the shell after a stem separation it ran for us finished.</summary>
    public void RefreshStemAvailability()
    {
        HasStems = _stemMixer?.HasStems == true;
        RefreshBackingStems();
        RefreshStemSeparationEstimate();
    }

    /// <summary>The front door loaded a song: make it the run's song and set up
    /// Get Ready on the path the request names, else the rail's pick.</summary>
    public void PrepareRun(RunRequest request)
    {
        var item = request.Song;
        _flowSong = item;
        FlowSongTitle = item.IsOwnChart ? item.Title : item.Inner!.Song.DisplayTitle;
        PreparePrePlay();
        if (request.ArrangementKey is not { } key) return;
        SelectedFlowArrangement = FlowArrangements.FirstOrDefault(o => string.Equals(
            LivePlayProfileRecorder.ArrangementKeyFor(o.Arrangement), key, StringComparison.OrdinalIgnoreCase))
            ?? FlowArrangements.FirstOrDefault(o => MatchesRailPick(o, key))
            ?? SelectedFlowArrangement;
    }

    /// <summary>Start after checking the tuning: remembers it so the next
    /// song in the same tuning shows the verified badge instead of nagging.</summary>
    [RelayCommand]
    private void ConfirmTuning()
    {
        // Neither the drop tuner nor the tuning-match shift tuned the guitar to the
        // CHART's tuning, so neither may record it as verified.
        if (SelectedFlowArrangement != null && !_dropTuner.IsOn &&
            _tuningMatch.EffectiveSemitones == 0)
        {
            var config = _config.LoadAppConfig();
            config.LastVerifiedTuning = SelectedFlowArrangement.TuningLabel;
            _config.SaveAppConfig(config);
        }

        _startCountdown();
    }

    /// <summary>Always available: start without any tuning claim.</summary>
    [RelayCommand]
    private void SkipTuning() => _startCountdown();

    // ── Header ───────────────────────────────────────────────────────────────

    /// <summary>The song's artist, beside the title in the header lockup.
    /// Empty when the library never had one — the header then just shows the
    /// title rather than a placeholder.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFlowSongArtist))]
    private string _flowSongArtist = "";

    public bool HasFlowSongArtist => !string.IsNullOrWhiteSpace(FlowSongArtist);

    /// <summary>
    ///     The header's title: the song's own title, because the artist sits beside it.
    ///     <see cref="FlowSongTitle" /> is "Artist - Title" for the screens that print no
    ///     artist, and here it read "3 Doors Down - When I'm Gone  3 Doors Down".
    /// </summary>
    [ObservableProperty] private string _flowSongName = "";

    /// <summary>The song's own title when an artist is printed beside it, else the full "Artist - Title".</summary>
    internal static string HeaderTitle(string title, string artist, string fullTitle) =>
        title.Length > 0 && artist.Length > 0 ? title : fullTitle;

    /// <summary>
    ///     Is an input actually open? The nearest real signal the engine has —
    ///     <c>InputSampleRate &gt; 0</c> means a capture device is running, which
    ///     is what <c>LivePlayViewModel</c> itself tests. It is NOT "a guitar is
    ///     plugged into it": nothing in the stack can know that, so the chip says
    ///     "input" and the tuner's own readings are what prove a guitar is there.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InputChipLabel))]
    private bool _isInputOpen;

    /// <summary>The engine's REAL measured output latency, in ms. Zero means no
    /// engine or no device — never a fabricated figure.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InputChipLabel))]
    private double _preRunLatencyMs;

    /// <summary>"INPUT · 12 MS" when a device is open, else "NO INPUT".</summary>
    public string InputChipLabel => IsInputOpen
        ? _localization.Format("PlayMode_GetReady_InputChip", PreRunLatencyMs)
        : _localization["PlayMode_GetReady_NoInput"];

    /// <summary>Best accuracy on the SELECTED path, formatted, or empty when it
    /// has never been finished.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFlowBest))]
    [NotifyPropertyChangedFor(nameof(FlowBestHeaderLabel))]
    private string _flowBestLabel = "";

    /// <summary>The grade letter that goes with <see cref="FlowBestLabel" />.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FlowBestHeaderLabel))]
    private string _flowBestGrade = "";

    public bool HasFlowBest => !string.IsNullOrEmpty(FlowBestLabel);

    /// <summary>"BEST 97.4% · A" — hidden entirely when this path has never been
    /// finished, rather than reading "BEST 0.0% · F".</summary>
    public string FlowBestHeaderLabel => HasFlowBest
        ? _localization.Format("PlayMode_GetReady_Best", FlowBestLabel, FlowBestGrade)
        : "";

    /// <summary>"E STANDARD · CAPO 2" for the selected path — the same sentence
    /// the Song Library's tuning column shows, so the two screens cannot
    /// disagree about what the guitar has to be set to.</summary>
    [ObservableProperty] private string _flowTuningAndCapoLabel = "";

    /// <summary>True when the chart needs the guitar changed before playing (a
    /// non-standard tuning or a capo) — the header lockup goes amber.</summary>
    [ObservableProperty] private bool _flowTuningNeedsAttention;

    /// <summary>The tuner's heading: the tuning the strings are checked against. The chart's,
    /// or the player's own while the song is shifted to it.</summary>
    [ObservableProperty] private string _flowTunerTarget = "";

    /// <summary>Under <see cref="FlowTunerTarget" />: whose tuning it is.</summary>
    [ObservableProperty] private string _flowTunerTargetCaption = "";

    // ── How it plays ─────────────────────────────────────────────────────────

    public double RunScrollSpeedMinimum => HighwaySpeedPolicy.MinScrollSpeed;
    public double RunScrollSpeedMaximum => HighwaySpeedPolicy.MaxScrollSpeed;

    /// <summary>One step of the −/+ pair, matching the numeric field it
    /// replaced.</summary>
    public const double ScrollSpeedStep = 0.1;

    /// <summary>
    ///     "2.3 S ON SCREEN" — what the scroll-speed number MEANS, derived and
    ///     never printed as a constant. Scroll speed is in Rocksmith units where
    ///     lower is faster, so the raw number tells a player nothing;
    ///     <c>HighwaySpeedPolicy.HorizonMs</c> folds it together with the
    ///     highway's own draw distance (both live settings) into the seconds of
    ///     chart the board really holds.
    /// </summary>
    public string RunVisibleSecondsOnScreenLabel =>
        _localization.Format("PlayMode_GetReady_OnScreen",
            HighwaySpeedPolicy.HorizonMs((float)RunScrollSpeed,
                (float)_projectState.HighwayDrawDistanceZ) / 1000f);

    [RelayCommand]
    private void ScrollSpeedDown() =>
        RunScrollSpeed = Math.Round(
            Math.Max(RunScrollSpeedMinimum, RunScrollSpeed - ScrollSpeedStep), 1);

    [RelayCommand]
    private void ScrollSpeedUp() =>
        RunScrollSpeed = Math.Round(
            Math.Min(RunScrollSpeedMaximum, RunScrollSpeed + ScrollSpeedStep), 1);

    /// <summary>
    ///     Makes THIS run's scroll speed the standing one: writes it to
    ///     <c>AppConfig.HighwayScrollSpeed</c> and turns the global override on,
    ///     which is exactly the pair Settings → Graphics writes. Scroll speed is
    ///     the only per-run value on this screen — hit window, chord strictness
    ///     and the CQT verifier are already app-wide and persist the moment they
    ///     are changed.
    /// </summary>
    [RelayCommand]
    private void SaveRunSettingsAsDefault()
    {
        var config = _config.LoadAppConfig();
        config.HighwayScrollSpeed = RunScrollSpeed;
        config.HighwayScrollSpeedOverrideEnabled = true;
        _config.SaveAppConfig(config);
        RunScrollSpeedIsFromChart = false;
        IsRunSpeedSavedAsDefault = true;
    }

    /// <summary>Latches once the standing speed has been written this visit, so
    /// the action can confirm it did something.</summary>
    [ObservableProperty] private bool _isRunSpeedSavedAsDefault;

    // ── Backing track ────────────────────────────────────────────────────────

    /// <summary>The separated stems, WITHOUT the "Original Mix" master strip —
    /// the master is the thing the stems replace, not one of them.</summary>
    public ObservableCollection<StemTrackViewModel> BackingStems { get; } = [];

    /// <summary>
    ///     How long separating this song will probably take on this machine, or
    ///     empty before the machine has ever finished one. Derived from the
    ///     measured rate in <c>AppConfig.StemSeparationSecondsPerAudioSecond</c>
    ///     times this song's real length — there is no constant to fall back on,
    ///     so an unmeasured machine shows the action with no estimate at all.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStemSeparationEstimate))]
    private string _stemSeparationEstimateLabel = "";

    public bool HasStemSeparationEstimate => !string.IsNullOrEmpty(StemSeparationEstimateLabel);

    // ── Footer ───────────────────────────────────────────────────────────────

    /// <summary>Raised by the footer's "T" hint / tuner action; the shell owns
    /// the tuner dialog, exactly like <c>StemSeparationRequested</c>.</summary>
    public event Action? TunerRequested;

    [RelayCommand]
    private void OpenTuner() => TunerRequested?.Invoke();

    // ── Refresh ──────────────────────────────────────────────────────────────

    /// <summary>
    ///     Stamps the practice store's per-arrangement best onto a path row. The
    ///     store is keyed by the SAME pair <c>LivePlayViewModel</c> records under
    ///     — a mismatch here would silently report every path as unplayed, which
    ///     is indistinguishable from a genuinely new song.
    /// </summary>
    private ArrangementOption ApplyArrangementBest(ArrangementOption option)
    {
        var songKey = DotCharter.Services.Audio.LivePlay.LivePlayProfileRecorder.SongKeyFor(
            _projectState.CurrentProjectPath, _projectState.CurrentSongIdentity);
        var stats = _stats.GetSongStats(songKey,
            DotCharter.Services.Audio.LivePlay.LivePlayProfileRecorder.ArrangementKeyFor(option.Arrangement));

        if (stats is { BestAccuracy: > 0 })
        {
            option.BestAccuracy = stats.BestAccuracy;
            option.BestLabel = FormatAccuracy(stats.BestAccuracy);
        }
        else
        {
            option.BestAccuracy = null;
            option.BestLabel = "";
        }

        return option;
    }

    /// <summary>A path's best, as Song select's row prints the same figure (<see cref="PlaySongItem.AccuracyLabel" />).</summary>
    internal static string FormatAccuracy(double accuracy) => PercentText.Format(accuracy, 1);

    /// <summary>
    ///     Everything on the screen that depends on WHICH path is selected.
    ///     Called from <c>OnSelectedFlowArrangementChanged</c> and from
    ///     <c>PreparePrePlay</c>, so switching path re-answers the header, the
    ///     tuning lockup and the scroll-speed meaning together.
    /// </summary>
    private void RefreshGetReadyForArrangement(ArrangementOption? option)
    {
        FlowBestLabel = option?.BestLabel ?? "";
        FlowBestGrade = option is { BestAccuracy: { } acc }
            ? GradeCalculator.Label(GradeCalculator.FromAccuracy(acc))
            : "";

        // The drop tuner and "Play in my tuning" verdicts are per path; their Changed
        // re-answers the lockup. The drop tuner first: it decides whether the other is live.
        _dropTuner.Refresh(option);
        _tuningMatch.Refresh(option);
        RefreshTuningLockup(option);

        OnPropertyChanged(nameof(RunVisibleSecondsOnScreenLabel));
    }

    /// <summary>The tuning lockup: what the guitar has to BE (<see cref="TuningLockup" />).</summary>
    private void RefreshTuningLockup(ArrangementOption? option)
    {
        var lockup = TuningLockup.Compose(option != null, option?.Arrangement.Capo ?? 0, _dropTuner.IsOn,
            _tuningMatch.EffectiveSemitones != 0, option?.TuningDisplayLabel ?? "", _dropTuner.StandardTuningName,
            _tuningMatch.MyTuningName, option?.UniformTuningStep, _localization);
        FlowTuningAndCapoLabel = lockup.Label;
        FlowTuningNeedsAttention = lockup.NeedsAttention;
        FlowTunerTarget = lockup.TunerTarget;
        FlowTunerTargetCaption = lockup.TunerCaption;
    }

    /// <summary>How far above the chart's tuning the guided check aims the strings: the song
    /// shift while playing in the player's tuning, or back up to standard while the drop tuner
    /// brings the input down. Never both — the drop tuner wins.</summary>
    private int GuidedTuningTargetTranspose =>
        _dropTuner.IsOn ? -_dropTuner.EffectiveSemitones : _tuningMatch.EffectiveSemitones;

    /// <summary>The player flipped the drop tuner, or the path changed its verdict: tell
    /// "Play in my tuning" whether it is overruled, then re-answer what both feed.</summary>
    private void OnDropTunerChanged()
    {
        _tuningMatch.SetDropTunerOn(_dropTuner.IsOn);
        OnTuningMatchChanged();
    }

    /// <summary>The player flipped "Play in my tuning" or picked another tuning of
    /// their own: re-answer the lockup, and re-aim a running guided check at the
    /// strings the run will now expect.</summary>
    private void OnTuningMatchChanged()
    {
        RefreshTuningLockup(SelectedFlowArrangement);
        if (_navigator.IsTuningCheckScreen && GuidedTuningTargetTranspose != _guidedTuningTranspose)
            BeginGuidedTuning();
    }

    /// <summary>(Re)starts the guided check on the selected path, aimed at the player's
    /// tuning while the song is shifted to it, or at standard under the drop tuner.</summary>
    public void BeginGuidedTuning()
    {
        _guidedTuningTranspose = GuidedTuningTargetTranspose;
        _guidedTuning.Begin(SelectedFlowArrangement?.Arrangement, _guidedTuningTranspose);
    }

    /// <summary>Song-level facts that do not change with the selected path.</summary>
    private void RefreshGetReadySongFacts()
    {
        FlowSongArtist = _flowSong?.Artist ?? "";
        FlowSongName = HeaderTitle(_flowSong?.Title ?? "", FlowSongArtist, FlowSongTitle);
        IsRunSpeedSavedAsDefault = false;
        _tones.AreToneApproximationsExpanded = false;
        RefreshBackingStems();
        RefreshStemSeparationEstimate();
    }

    /// <summary>Rebuilds the per-stem rows from the real mixer, dropping the
    /// master strip. Called whenever stem availability changes.</summary>
    private void RefreshBackingStems()
    {
        BackingStems.Clear();
        if (_stemMixer?.Tracks == null) return;
        foreach (var track in _stemMixer.Tracks.Where(t => !t.IsMasterMix))
            BackingStems.Add(track);
    }

    private void RefreshStemSeparationEstimate()
    {
        var rate = _config.LoadAppConfig().StemSeparationSecondsPerAudioSecond;
        var seconds = StemSeparationCost.EstimateSeconds(rate, _projectState.TotalAudioLengthMs / 1000.0);
        if (seconds is not { } s)
        {
            // Never measured on this machine (or no audio yet) — the action ships
            // WITHOUT an estimate rather than with a made-up one.
            StemSeparationEstimateLabel = "";
            return;
        }

        var loc = _localization;
        StemSeparationEstimateLabel = s >= 90
            ? loc.Format("PlayMode_GetReady_StemEstimate_Min", Math.Round(s / 60.0))
            : loc.Format("PlayMode_GetReady_StemEstimate_Sec", Math.Round(s / 5.0) * 5);
    }

    /// <summary>
    ///     One tick of the Get Ready screen's live readouts, driven by the view's
    ///     own timer (the SAME clock and the SAME capture tap the settings
    ///     modal's meter uses — no second audio pump). A no-op off the screen.
    /// </summary>
    public void PollGetReadyMeters()
    {
        if (!_navigator.IsTuningCheckScreen) return;
        GetReadyMeterPolls++;

        _sampleInputLevel();
        IsInputOpen = _audio.InputSampleRate > 0;
        PreRunLatencyMs = _audio.MeasuredOutputLatencyMs;
    }

    /// <summary>Counts how many times the view has driven this screen's meters.
    /// The poll is the one thing here with a clock in it, so this is the seam a
    /// test uses to assert it runs on the screen and NOT off it.</summary>
    internal int GetReadyMeterPolls { get; private set; }

    internal bool CanHandleGetReadyKeys => _navigator.IsTuningCheckScreen && _keysFree();

    /// <summary>
    ///     Takes the Get Ready screen's key presses from <paramref name="keys" />,
    ///     which the view hosting the screen publishes into
    ///     (<see cref="Input.GetReadyKeyRouter" /> decides what each key means).
    /// </summary>
    public void AttachKeySource(IKeyGestureSource keys) => _getReadyKeys.Attach(keys);

    public void DetachKeySource(IKeyGestureSource keys) => _getReadyKeys.Detach(keys);
}
