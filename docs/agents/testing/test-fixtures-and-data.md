# Test fixtures, local data and public-tree rules

Detail moved out of `DotCharter.Tests/AGENTS.md` (#1705); that file is the router.


**Comparing totals:** a worktree count and a main-checkout count differ for two
reasons, neither a regression. `DotCharter.Tests/LocalOnly_*.cs` is git-ignored,
so those probes (some with no env gate and no `Assert`, by design) run only in the
owner's checkout; and `TestData/` is only found by a worktree INSIDE the repo.
Do not report the difference as a finding.

**Local corpus:** the owner's corpus lives in sibling `DotCharter-local/TestData`,
exposed through the ignored root `TestData/` junction. Never remove it during
worktree/output cleanup; an external worktree needs its own link.

**No machine paths, no real names (public repo).** `Infrastructure/PersonalDataLintTests`
fails the gate when a TRACKED text file (`git ls-files`, so git-ignored `LocalOnly_*`
probes are exempt) holds a real name, a personal e-mail or an owner-machine path; its
patterns live in that file and, mirrored, in the public export's leak check
(`tools/release/PublicSnapshot.psm1`), which `Infrastructure/PublicSnapshotExportTests`
keeps equal. Sample data uses neutral names; synthetic paths use
generic examples (`E:\Rocksmith\dlc`). A test that needs the owner's files finds them
through `Infrastructure/LocalFixtures` and SKIPS cleanly when they are absent:

| Variable / source | What it points at | Used by |
|---|---|---|
| `DOTCHARTER_RS7_DIR` | the folder of RS7 (7-string) reference packages + note sheets | the plugin's RS7 read-back tests (the package reader is an optional plugin, #889) |
| `DOTCHARTER_RS2014_DIR` | a Rocksmith 2014 install root; unset = the install the plugin's locator detects | the plugin's owner-only package tests, `TestRsGameTables` (the game tables, #755) |
| `DOTCHARTER_RS_GEAR_DIRS` | folders (`;`-separated) of gear manifests and soundbanks already extracted from the game's gear archive, flat; beats the install for `TestRsGameTables` (a partial extract compares only the groups it holds) | `LocalRsGameTablesTest`, every test that calls `TestRsGameTables.UseReal()` / `TryReal()` |
| `DOTCHARTER_RS_GAME_TABLES_DUMP` | a folder OUTSIDE the repo that `LocalRsGameTablesTest` writes each group's canonical text to, to diff a hash mismatch | `LocalRsGameTablesTest` |
| `DOTCHARTER_LYRIC_MODEL_DIRS` | lyric model folders (`;`-separated, each with `model.onnx` + `vocab.json`), e.g. a re-exported, stripped archive pair (#222; the published v1 archives fail the scan on purpose, they are stripped in memory instead). The graph scan fails a `Reshape allowzero`; the DirectML smoke encodes 24 s on DirectML and on the CPU and needs ≥95 % argmax agreement (skips without a DirectML adapter) | `Services/Audio/Lyrics/LyricModelGraphTests`, `LyricModelDirectMlSmokeTests` |
| `DOTCHARTER_RS_KEYS` | a file holding the owner's Rocksmith keys — an `appconfig.json` (its `RocksmithKeys`) or an old `rocksmith-keys.txt` (#756, #774; format in `docs/agents/services/parsing-psarc.md`). Read only. The user's own config folder is never read (#1196): point it at a COPY outside `%APPDATA%\DotCharter`; a path inside is refused. Without it the process runs on SYNTHETIC keys and every test that opens a stock package calls `TestRocksmithKeys.RequireRealKeys()` and skips | the plugin's read-back tests, `LocalFixtures.RocksmithInstall` |
| `DOTCHARTER_SPLIT_BASELINE` (`record`/`compare`) and its siblings | the package-reader split baseline (#899): it reads the owner's library through the package reader, so it lives with the plugin, with its runner script (#889). Hashes and counts only, written OUTSIDE the repo; every random or clock-drawn export value is pinned (`RocksmithBuildIdentity`), so two runs are byte-identical. The writer's intended changes it projects out are listed in `docs/agents/services/export-companions.md` (#907) | the plugin's tests |
| `DOTCHARTER_LYRIC_CORPUS`, `DOTCHARTER_LYRIC_SOURCES` (+ `DOTCHARTER_LYRIC_MODELS`, `DOTCHARTER_LYRIC_STEM_MODELS`, `DOTCHARTER_LYRIC_PROBE_OUT`) | the lyric probe corpus (#237), all OUTSIDE the repo: the built corpus (`corpus.json` + raw 16 kHz audio per song), the `*.lyric-truth.json` sources it is built from (the romaji charts from `TestData/EOF`; the stock English ones from the add-on's lyric-truth exporter (its `Local/` probes)), the lyric model root, the stem model folder and the report folder. Recipe in `docs/agents/services/lyric-autosync.md` § Probes | `Services/Audio/Lyrics/Probes/LyricCorpusBuildProbeTests`, `LyricCorpusProbeTests` |
| `DOTCHARTER_LYRIC_CASE_TEXT`, `DOTCHARTER_LYRIC_CASE_STEM` (+ `DOTCHARTER_LYRIC_CASE_MODE`: `auto`, `english`, `multilingual`, `-solo` suffix; `DOTCHARTER_LYRIC_MODELS`, `DOTCHARTER_LYRIC_PROBE_OUT`) | one local case: a lyric sheet and its vocal stem, both OUTSIDE the repo; writes every syllable's time, score and review flags (#1453) | `Services/Audio/Lyrics/Probes/LyricSheetCaseProbeTests` |
| `DOTCHARTER_BENCH_TUNING_SHIFT` | a file path the live pitch-shift CPU table is written to (#627); unset = the test skips. Native engine on the headless Null device, no sound card; local measurement, asserts no timing. Run with `Invoke-Gate.ps1 -FilterClass "*TuningShiftCpuBenchTests"` (~5 min) | `Audio/TuningShiftCpuBenchTests` |
| `DOTCHARTER_GRIP_CORPUS` | one or more `tools/chart-eval` corpus files (`;`-separated) of finished RS-XML charts; the probes count the fingering findings (E04, I44, I46, D114-D117) and D123 to D127 (charters' FHPs, auto FHP, the fix) and print samples, asserting nothing | `Services/Editing/Validation/GripFindingsCorpusProbeTests`, `SlideHandShiftCorpusProbeTests`, `FhpHandFindingsCorpusProbeTests` |
| `TestData/` (the junction above) | the corpus | `GpRealArtifactImportTests`, `GpLegacyImportTests`, `PlayheadContinuityProbeTests` |
| `DOTCHARTER_FIX_CORPUS_PROBE=1` | counts, over the `TestData/RsCharter` projects, what the Issues-tab fixes for D53, I42, D51, I43, I20, L15 and E06 clear (#1365), asserting nothing | `Services/Editing/Validation/FindingFixCorpusProbeTests` |
| `DOTCHARTER_LET_RING_CAPTURE` | output folder for the owner's let-ring timeline before and after the editor command | `Rendering/HandShapeGhostGemCaptureTests.Capture_LetRingHandShapesBeforeAndAfter` |
| `Documents\Ample Sound\Tabs\Guitar` | the Ample Sound sample GP5 | `GpLegacyImportTests` |

Never put a default machine path in code — set the variable in your own environment.

**Every tracked binary or data fixture has a row in `DotCharter.Tests/Fixtures/PROVENANCE.md`** (path, origin, licence; a trailing `/` covers a folder). `Infrastructure/FixtureProvenanceLintTests` fails the gate on a fixture without a row and on a row whose file is gone. Never commit a recording or a note-for-note transcription of a real song: fixtures are self-made or vendored under a licence that allows it.

**No package reader in the public tree (#892).** `Infrastructure/PublicTreeHasNoPackageReaderTests` scans every tracked text file, comments included, for reader and game-package names and fails a tracked `.psarc`/`.sng`/`.bnk`/`.wem`; reword to "the package reader" rather than add to its `Allowed` list, whose entries must still exist and still hit.

**No credential shapes either.** A test that needs a token-shaped value takes it
from `Services/Diagnostics/FakeSecrets.cs` (split at the prefix in the source,
FAKE in the body); `Services/Diagnostics/FakeSecretFixtureTests` fails the gate on
a contiguous `ghp_…` / `github_pat_…` / `AKIA…` / `xoxb-…` / `sk-…` / JWT / PEM
private key in any tracked file, or a tracked `.pfx/.p12/.pem/.key/.snk/.jks`.
`gitleaks dir . --config .gitleaks.toml` runs clean over the tree; its allow-list
holds domain data only (gear keys), never a fixture.
