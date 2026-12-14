# Test conventions

Detail moved out of `DotCharter.Tests/AGENTS.md` (#1705); that file is the router.


- **The test process never touches the user's real folders (#1196).**
  `Infrastructure/TestProcessIsolation` runs before any test (module initializer
  and `TestEntryPoint.Main`): it sets `DOTCHARTER_DATA_ROOT` to a fresh
  `%TEMP%\dotcharter-test-roots\<pid>-<guid>` (config, logs, every cache; child
  processes inherit it) and turns on `UserDataFolders.ForbidRealFoldersForTesting`,
  so resolving `%APPDATA%\DotCharter*` or `%LOCALAPPDATA%\DotCharter*` throws.
  Per-test roots (`UseDataRootForTesting`, `WritablePaths.OverrideRootsForTesting`)
  still stack on top. A new module initializer calls `TestProcessIsolation.Apply()`
  first: initializers run before Main in no promised order.
  `Services/Infrastructure/RealUserFolderGuardTests` proves the guard.
- **Every change brings its own test.** New behaviour ⇒ a default-gate test; a
  new or edited VIEW ⇒ a construction + attach + layout smoke test (root
  `AGENTS.md` lists the XAML faults that build clean and fail at runtime).
- **Prove a new guard is not vacuous.** Break the thing it guards, watch it fail,
  restore. Tests here have passed for weeks against fixtures that already
  violated the rule.
- **A view that failed to style still ARRANGES — it just has no size.** Assert
  measured bounds, not existence.
- **A default-gate test may not build an `ItemsControl`'s Items.**
  `ItemCollection.Add` reaches `Dispatcher.VerifyAccess()`: it passes alone and
  throws in the full gate. Split it the way `UI/MenuFlyoutPrewarmerTests`
  (pure, gate) and `Perf/MenuFlyoutPrewarmUiPerfSmokeTests` (real trees, inside
  `HeadlessSessionFixture.Dispatch`) are split.
- **A guard over a hand-maintained PARALLEL LIST** (a `CopyFrom`, a comparer, a
  reader/writer pair) **is REFLECTION, never a lint that names fields.** Reuse
  `Infrastructure/DomainFieldProbe` (`Populated`, `Alternate`) and
  `Infrastructure/DeepCompare`, as `DomainCloneCoverageTests`,
  `ChartActionFieldCoverageTests` and `RscpFixtureCoverageTests` do. The value
  generator THROWS on a type it cannot fill, and every opt-out is a
  `FieldExclusion` with a REASON whose property is asserted to still exist.
- **A zero-allocation claim goes through `Infrastructure/AllocationProbe`**
  (per-thread counter, cheapest of several batches), and a RATIO claim through
  `AllocationProbe.MeasureCheapest` — never a single-window
  `Assert.Equal(0, …)` and never `GC.GetTotalAllocatedBytes`. Linted by
  `Infrastructure/AllocationAssertionLintTests`; the exemption is
  `*UiPerfSmokeTests`, not the `Perf/` folder. **Never widen a budget to a
  non-zero number to make a reading go away.**
- **Ambient state is restored on the FAILURE path** (`try/finally`).
  `LocalizationService.SetConfiguredCulture` writes the PROCESS-WIDE default
  culture, so every process-wide culture write — direct, or through product code such as
  `OnboardingWizardRig`, `GeneralSettingsViewModel`, `BackupMigrateViewModel` or
  `ToolTipHoverPolicy.Apply` over the real `LocalizationService.Instance` — belongs in
  `[Collection("LocalizationSingleton")]`. `CultureInfo.CurrentCulture =` and
  `CurrentUICulture =` are scoped to the calling flow and need no collection; a write
  through a fake or recording localization lands on that instance, which
  `CultureCollectionLintTests` lists with a witness.
  `Infrastructure/CultureCollectionLintTests` matches a list of such
  constructions: **add to it whenever a product type that writes the culture
  becomes reachable from a test.**
- **A class that takes an `ILocalizationService` gets `Infrastructure/FakeLocalization`,
  never `LocalizationService.Instance`.** `FakeLocalization.English()` answers with
  the English resx and formats arguments invariantly; `KeysOnly()` answers with the
  key (`Key(arg, …)` when formatted) so a test can pin WHICH key without its wording.
  Neither touches the process culture, so neither needs `LocalizationSingleton`;
  the singleton stays only where a test drives the culture or the UI reads it.
- **`PedalboardViewModel` and `PlayModeViewModel` are built through
  `Infrastructure/TestRigBuilders`** (`.Pedalboard(…)`, `.PlayMode(…)`). Their
  services are REQUIRED (#661); the builder fills every one a test does not name
  with an in-memory or inert fake (`Infrastructure/InertServices.cs`), so a
  fixture names only what it asserts on.
- **Remove every process-global class handler a test installs.**
  `ToolTipHoverPolicy.Apply()` hooks `ToolTip.TipProperty.Changed` for the whole
  process; call `ToolTipHoverPolicy.ResetForTesting()` in `Dispose`. The tell of a
  leaked handler: a whole class dies at once with `The calling thread cannot
  access this object` and passes in isolation.
- **A view model's bound collections are read through the dispatcher that owns
  them.** An INLINE fake dispatcher cannot pin thread affinity (it runs the
  delegate on whichever thread dispatched it, often the pool) — use a real
  single-threaded pump, as `UI/ViewModels/Editor/StemMixerTracksThreadAffinityTests`
  does. To read while a worker may be applying, use
  `Infrastructure/GatedInlineDispatcher` (one type — no private copies) or
  `OnboardingWizardRig.InlineDispatcher.Read<T>`; anything that CAN wait settles
  first (`rig.SettleAudioProbe()`).
- **Settle on the thing you are about to read, never on a count.** The stem mixer
  adds stem strips and only THEN inserts the master strip, so `Tracks.Count > 1`
  is true one line early (pinned by
  `UI/ViewModels/Editor/StemMixerRebuildSettleTests`); settling early can return
  a wrong ANSWER, not just throw.
- **A real native engine, or a write to `DCA_ENABLE_NULL_DEVICE` /
  `DCA_NULL_DEVICE_MANUAL`, belongs in `[Collection("NativeEngine")]`** — the
  engine reads those process env vars at construction. Enforced by
  `Infrastructure/NativeEngineCollectionLintTests`; `LocalOnly_*` files are
  excluded from it and need the attribute by hand. A NEW test that wants the null
  device sets `JuceEngineConfig.EnableNullDevice` (per engine, ABI v41) rather
  than the env var; PRODUCT code may not name the env vars at all
  (`Infrastructure/ProductNullDeviceEnvLintTests`, #85).
- **alphaTab is process-global: every call goes through
  `Services/Infrastructure/AlphaTabRuntime.RunExclusive(`** (`Score.ResetIds()`
  rewinds a static counter written into the `.gp`). Region-aware lint
  `GpExporterExclusivityLintTests` plus behavioural `GpExporterConcurrencyTests`.
- **A stress test gives every thread a fixed iteration count**, never
  `while (!stop)` — waiting threads queue allocations and kill the testhost.
- **Pure over timed:** pure state machines with injected clocks (unix-ms passed
  in) over sleeps — see the speed-ladder, latency-calibration and restart-policy
  tests.
- **A wait CAP is a deadlock detector (60 s), never a budget.** Where a timing
  claim is unavoidable, bound it by something the same run MEASURED. A fixed
  sleep followed by one read is a coin flip wearing an assertion; replace it with
  a yielding poll whose expiry is ASSERTED (with a message saying the box was
  starved), never discarded. **Never `SpinWait` for another thread's work** — a
  hot spin starves the pool thread it waits on; `await`.
- **A diagnostic file a test writes goes under `Infrastructure/TestArtifactRun.Directory(root)`**
  (one folder per test-host process, created with its parents): shards and side-by-side
  gates otherwise overwrite or interleave one fixed file name.
- **A timeout that expires SILENTLY makes the test vacuous, not red** — a
  rendezvous half, a `SpinOnce` budget or a fixed sleep before an early `return`
  reports PASSED. Assert that each wait was satisfied before asserting on what
  followed it.
- **Never sleep before a "has not happened yet" assertion** — it only opens a
  window for the legitimate path to happen. Check immediately, and make any
  product timeout the test depends on long (a delay it awaits out, not a race).
- **A test that drives a REAL child process hands in its own deadlock-detector
  timeout** (minutes), never inherits the product's, and asserts no wall clock.
  A child whose output a test reads runs through `Infrastructure/BoundedProcess`
  (concurrent drains, one cap, tree kill on overrun), never `ReadToEnd()` before
  `WaitForExit`; a tree a test must see killed is an `Infrastructure/OwnedChildTree`
  (its own lock file, never a machine-wide process-name diff).
- **"X waits for Y" is observed, not assumed:** run X on an `Infrastructure/ParkedCall`
  and release Y only once X is SEEN parked (`WaitUntilParkedOrReturnedAsync`); a
  `Task.Run` plus a delay passes with the wait removed. Waits on other threads go
  through `Infrastructure/BoundedWait` (60 s, names what it waited for).
- **Process-wide state a fixture sets is restored to what it WAS**: the null-device
  variables through `Infrastructure/NullDeviceEnvScope`, an `AppContext` switch in a
  `finally`; an env-driven resolver takes an injected lookup instead of writing the
  process environment. A test never rewrites a tracked file (regeneration is an
  explicit opt-in variable).
- **Read child-process logs lazily for failure diagnostics**, with read/write/delete
  sharing and an I/O/access-denied fallback so a diagnostic cannot mask the exit
  code or timeout. `Services/Update/UpdaterScriptBuilderTests` covers matching
  exits, a live writer, an exclusive lock and a missing log.
- **`AtomicFile` concurrency:** a torn read in `AtomicFileTests` is a real
  regression; an `UnauthorizedAccessException` from `ReplaceWithRetry` means
  something opened the file WITHOUT share-delete (our readers use
  `AtomicFile.ReadAllText`; the replace goes through
  `Infrastructure/Storage/WindowsPosixRename`).
- Codecs and parsers get dedicated `*Tests` with realistic + malformed inputs
  (e.g. `LrcLyricsParserTests`).
- Some `JuceSharp` / stem-separation / child-process tests are
  environment-flaky — compare against a clean tree before blaming your change.
- `InternalsVisibleTo` lets tests reach `internal` seams; use them instead of
  loosening production visibility.
