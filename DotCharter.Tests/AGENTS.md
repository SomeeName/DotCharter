# DotCharter.Tests Agent Guide

xUnit v3 suite on Microsoft.Testing.Platform, covering every other project. `Avalonia.Headless`
+ `Avalonia.Skia` for view-model and headless-UI tests. **Re-count, never carry a number
forward**: `tools/agent/Invoke-Gate.ps1` prints the live count on every run. The human
guide is [README.md](README.md). Detail lives in [docs/agents/testing/](../docs/agents/testing/);
read the routed file before you touch that area and update it in the same change. How each
rule was learned: `git log -p DotCharter.Tests/AGENTS.md` and the routed files.

## Standing rules (every test)

- **Every change brings its own test, and the test is proven not vacuous**: break the thing,
  watch it fail, restore.
- **No wall-clock assertion in the default gate.** Assert structure, log timing. Prefer a pure
  type with an injected `TimeProvider` (`Infrastructure/StepTimeProvider`) over `Thread.Sleep`;
  never sleep before a "has not happened yet" assertion. A wait cap is a deadlock detector
  (60 s), never a budget.
- **The test process never touches the user's real folders (#1196).**
  `Infrastructure/TestProcessIsolation` points `DOTCHARTER_DATA_ROOT` at a fresh temp folder;
  resolving the real `%APPDATA%\DotCharter*` throws. Restore any ambient or process-wide state
  on the failure path too.
- **Headless-UI classes** (`*UiPerfSmokeTests`) carry `[Collection("HeadlessUI")]`, run as their
  OWN process (never in the default gate), and a dispatch owns its app: nothing it boots may
  outlive it.
- **A new/edited VIEW** gets a construction + attach + layout smoke test asserting a non-zero
  measure; the sweep (`Perf/UiSweepUiPerfSmokeTests` + `UiSweep.cs`) covers every view.
- **Public repo hygiene** (all enforced by gate lints): no machine paths or real names
  (`PersonalDataLintTests`), a provenance row for every tracked fixture
  (`Fixtures/PROVENANCE.md`), no package-reader or game-package names
  (`PublicTreeHasNoPackageReaderTests`), no credential shapes (take fake tokens from
  `Services/Diagnostics/FakeSecrets.cs`). A test that needs the owner's files goes through
  `Infrastructure/LocalFixtures` and SKIPS cleanly without them. Never put a default machine
  path in code.
- **Size budget (#1705):** a test file over 1,500 lines fails
  `Infrastructure/SourceFileSizeBudgetTests`; the two listed giants may only shrink. Split by
  topic into new classes, do not raise a ceiling.
- **Product size budgets count code only and fail on dodges (#1795):** a type over its budget
  is redesigned into collaborators with their own jobs; a new partial file
  (`PartialTypeRatchetTests`) or a helper that takes its parent (`ParentPassingLintTests`) fails.
- Some `JuceSharp` / stem-separation / child-process tests are environment-flaky: compare
  against a clean tree and check free RAM before blaming your change.
- `InternalsVisibleTo` lets tests reach `internal` seams; use it rather than loosening
  production visibility.

## Where the detail is

| Doing this | Read this |
|---|---|
| where a test belongs; what `Perf/`, `UI/Goldens/`, `Rendering/Headless/` mean | [test-layout.md](../docs/agents/testing/test-layout.md) |
| running the gate, shards, the release lane, headless, goldens; the exact commands | [test-running.md](../docs/agents/testing/test-running.md) |
| headless-UI suite rules (sharding, drain, harness faults, scrim) | [test-headless-ui-rules.md](../docs/agents/testing/test-headless-ui-rules.md) |
| conventions: isolation, timing, waits, ambient state, `AtomicFile`, allocation probes | [test-conventions.md](../docs/agents/testing/test-conventions.md) |
| environment variables, local corpus, fixtures, public-tree and credential rules | [test-fixtures-and-data.md](../docs/agents/testing/test-fixtures-and-data.md) |
| adding or editing a VIEW, or a sweep finding you did not expect | [ui-sweep.md](../docs/agents/testing/ui-sweep.md) |
| anything under `Perf/`, or a headless failure | [perf-harnesses.md](../docs/agents/testing/perf-harnesses.md) |
| a golden-frame / GPU test | [testing-headless-rendering.md](../docs/agents/testing-headless-rendering.md) |
| anything under `Ai/Dataset/` | [rig-dataset.md](../docs/agents/testing/rig-dataset.md) |
| AI eval, audio eval | [ai-eval.md](../docs/agents/testing/ai-eval.md), [audio-eval.md](../docs/agents/testing/audio-eval.md) |
| the Rocksmith gear audit and tone calibration harness | [rs-tone-coverage.md](../docs/agents/services/rs-tone-coverage.md) |
| the usage guide's screenshots (`docs/guide/`) | [docs/guide/README.md](../docs/guide/README.md) |

## The commit gate

Every code change is verified with `dotnet build` **and** the filtered `dotnet test` from the
root [AGENTS.md](../AGENTS.md) § Validation before it is committed (run it through
`tools/agent/Invoke-Gate.ps1`, see test-running.md).

## Keeping this current

When you change a routed harness, update its `docs/agents/testing/*.md` file in the same
change. Rules that apply to EVERY test belong here; harness detail and incident history do not.

- **Lints read the repo through `Infrastructure/RepoSnapshot`** (tracked list, file bytes/text, syntax trees: each read once per process, thread-safe). Do not run `git ls-files` or walk the tree in a new lint.
