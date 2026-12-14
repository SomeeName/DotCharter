# Headless-UI suite rules

Detail moved out of `DotCharter.Tests/AGENTS.md` (#1705); that file is the router.


- **Every `*UiPerfSmokeTests` class carries `[Collection("HeadlessUI")]`**, and
  every class that boots the headless session (`HeadlessSessionFixture.Get()`,
  `HeadlessUnitTestSession`, `HeadlessAppHelper`) is either in that collection or
  renamed to `*UiPerfSmokeTests` — `Infrastructure/HeadlessCollectionLintTests`
  (comment-stripped source for the use, reflection for the attribute, because a
  partial carries it on one part). Never put a default-gate class in `HeadlessUI`:
  `HeadlessSessionFixture.ShutdownAsync` resets `WritablePaths` overrides that two
  `CwdSerialized` classes own.
- **Dispatch through `HeadlessSessionFixture.Dispatch(…)`, never
  `HeadlessSessionFixture.Get().Dispatch(…)`.** It drains the app's Background
  prewarm chains inside the test's time, before Avalonia's per-test teardown
  (which RUNS the queue and throws after 5 s). Linted by
  `Infrastructure/HeadlessDrainLintTests`.
- **A dispatch owns its app: nothing it boots outlives it.** `Dispatch` releases
  the app afterwards: it closes open windows, disposes the container, undoes the
  app's process-wide hooks and stops running `DispatcherTimer`s. So a window or
  view a class caches is gone at the next dispatch; rebuild it on demand, as
  `EscapeKeyRoutingUiPerfSmokeTests.EnsureMainWindow` does. A process-wide hook
  added in `App` needs its `_processWideUnhooks` entry (`UI/IsolatedAppTeardownTests`).
  Before that, each dispatch leaked a whole app and the suite hung at 1,000+
  threads and 24 GB. **A scoped view model subscribed to a process-wide
  singleton is the same leak one level in**: `MainWindow.ReleaseForIsolatedTeardown`
  disposes the shell's `ScreenHost`s (and so their DI scopes), or every
  `MainWindow` dispatch pinned ~250 MB through
  `LocalizationService.Instance.PropertyChanged`
  (`Perf/IsolatedAppReleaseUiPerfSmokeTests`). **A class may cache a window in
  a static only until it closes** (clear the field in `Closed`):
  `Perf/HeadlessStaticLeakGuard` fails the dispatch that leaves a `Visual` or
  an `Application` in a static of this assembly — one dead window's Grids pin
  the NEXT app too, through Avalonia's thread-shared `TempDefinitions` (#250).
  **So is async work that resumes on the POOL and then dispatches**: a pool
  thread that reads `Dispatcher.UIThread` after the release can land between
  the next app's reset and its claim and BECOME its UI thread. A view model with
  such work stops dispatching in its `Dispose` (the container disposes it), as
  `StemMixerViewModel` does (#263; `UI/ViewModels/Editor/StemMixerReleaseTests`,
  `Perf/StemMixerReleaseUiPerfSmokeTests`).
- **The SETUP-side race is fixed (#192) by `Perf/HeadlessUiThreadClaim`**: a
  case used to die with `The calling thread cannot access this object` from
  `ServerCompositor..ctor` / `EnsureIsolatedApplication` when another thread (a
  pool continuation an earlier app started) read the dispatcher between
  Avalonia's reset and platform init and so BECAME the UI thread. The claim makes
  the session thread the UI thread first thing, under Avalonia's own lock, and
  logs every reclaim to `headless-uithread-claims.log` next to the test DLL
  (`Perf/HeadlessUiThreadClaimUiPerfSmokeTests` stages the theft). If that
  stack returns, check the log and the bindings
  (`Infrastructure/HeadlessDrainLintTests`); never "fix" it by widening a
  timeout. A case that fails after an earlier case died there (classes that
  cache one `MainWindow`, like `EscapeKeyRoutingUiPerfSmokeTests`) is collateral
  — read the whole run.
- **A message naming an orphaned `MediaContext` is not about the case it fails
  in:** an earlier case touched a live visual outside a dispatch. Fix that case.
- **The suite is SHARDED across concurrent processes** by
  `tools/ci/HeadlessShards.psm1`, shared by `Invoke-Gate.ps1 -Headless` (4),
  CI's `headless-ui` job (2: the private repo's runner has 2 vCPUs) and the
  release preflight (`-HeadlessShards`, default 4). Discovery (`--list-tests`
  with the suite's filter) names the classes; whole classes are dealt
  heaviest-first to the lightest shard by `tools/ci/headless-shard-weights.json`
  (measured seconds per class, under 4-shard contention); a class that file does
  not know is weighed by its case count, so a new class is assigned the day it
  compiles. Each shard names its classes with exact `--filter-class`es and the
  shards' TRX files are merged into one. **Each class still runs in ONE process
  with its cases in order**, so none of the session rules below change. Re-weigh
  after big moves with `Invoke-Gate.ps1 -Headless -UpdateShardWeights` (a stale
  file costs balance, never coverage). Pinned by
  `Infrastructure/HeadlessShardPlanTests`.
- **A run reporting fewer cases than discovery did has NOT RUN the rest** — they
  are not counted as failures. `Invoke-Gate.ps1 -Headless` names every
  discovered class that reported nothing and fails; `Invoke-HeadlessUiGate`
  (release) and `tools/ci/Invoke-HeadlessUiCi.ps1` (CI's `headless-ui` job)
  compare discovered against reported classes, re-run the missing ones in a
  fresh process, and block on a class that still reports nothing. A shard that
  crashes writes no TRX, so ALL its classes surface this way. They also grade
  every process's EXIT CODE with its results (`Test-HeadlessExitAccepted`): a
  shard that exits non-zero with no failure to show has its classes re-run the
  same way, and a retry or isolated process that does it blocks. A case that
  hits a harness fault again is unverified, and the release then records no
  green run. A discovery that exits non-zero is refused, never parsed
  (`Infrastructure/HeadlessGradingTests`). Settle an A/B
  only with an isolated re-run of the NAMED case.
- **One list of harness-fault needles**, `$script:HeadlessHarnessFaults` in
  `tools/ci/HeadlessShards.psm1` (`Test-HeadlessHarnessFault`): CI, the release
  preflight and `Invoke-Gate.ps1 -Headless` read it, and
  `Infrastructure/CiWorkflowLintTests` fails a script that spells a needle
  itself. `Invoke-Gate.ps1 -Headless` re-runs classes whose EVERY failure
  carries a needle, alone, up to `-RaceReruns` (2) times, and prints it as a
  re-run (`headless race re-run: PASSED|RED`); a failure without a needle or an
  absent class is never re-run away (`Get-HeadlessRaceRerunDecision`, pinned by
  `Infrastructure/HeadlessRaceRerunDecisionTests`). `Merge-Train.ps1` goes
  through it. `-RaceReruns 0` shows the raw first run.
- **The release blocks on this suite** (`tools/release/New-Release.ps1`
  preflight; `-SkipHeadlessUi` warns). It also re-runs every class that
  compares a width or a height (`$HeadlessLayoutFilter`) in `de-DE` and `ja-JP`
  (`$HeadlessSweepCultures`), because German and Japanese text is where layouts
  clip and overflow. A class that starts asserting widths or heights must join
  that filter, or sit in `NotCultureLayout` with the reason no language can
  change the size it asserts — `Infrastructure/HeadlessLayoutFilterLintTests`
  fails the gate otherwise. It reads comment- and literal-stripped `Assert.*(…)`
  calls and ignores a size checked only to be non-zero (`> 0`, `> 1`,
  `{ Width: > 1 }`), which is the construction smoke every view has. The other
  way round, a filter entry that compares no size fails it too, unless it
  asserts through an offender list (`LayoutThroughOffenderLists`: `UiSweep`).
- **The suite never reads the developer's config.** `HeadlessSessionFixture.Get()`
  claims a throwaway root with `WritablePaths.TryClaimRootsForTesting` (`Try…`,
  because the gate's `CwdSerialized` classes own the setter; pinned by
  `WritablePathsTests`) and seeds `LanguageCulture`, so the suite never follows
  the Windows language. `DOTCHARTER_HEADLESS_CULTURE=de-DE|ja-JP` picks one
  (`HeadlessSessionFixture.SweptCulture`).
- **The suite never probes the machine's tonelab pipes.** A real `TonelabSession`
  connects to the newest `tonelab-<pid>` pipe anywhere (another test process's
  mock, a running game). `HeadlessSessionFixture.Get()` sets `App.ComposeLast`, so
  the booted app and `App.ConfigureServices` carry `FakeTonelabSession`
  (`Perf/HeadlessAppTonelabIsolationUiPerfSmokeTests`); only a discovery of your
  own (`new TonelabSession(() => [...], ...)`) is allowed elsewhere
  (`Infrastructure/TonelabSessionConstructionLintTests`).
- **Never hard-code a count over derived markup or an English string in an
  assertion.** Derive it, or name the markup file in a comment so the next reader
  re-counts. Both shapes have rotted red here.
- **Modal scrim vs screen ground:** a MODAL scrim is `FireScrimFill` (~85 %,
  translucent); `FireOverlayFill` is the opaque gradient a SCREEN stands on.
  Asserted once, in `UI/FireTokenValueTests`; `Perf/` tests only assert that their
  overlay dims through the shared class.
- **Before blaming your change, reproduce on a clean tree and check free RAM** —
  a testhost killed by memory pressure reports `Fehler: 0` / `Bestanden!` with a
  total that moves. Run this suite yourself after a view change; the release is
  only the backstop.
