# `Audio/` — the playback service, its gates and the engine config (deep reference) — threading contracts

## Threading contracts

- `PositionChanged` is raised on a thread-pool timer thread (`System.Threading.Timer` since 0.49; the `System.Timers.Timer` it replaced allocated an `ElapsedEventArgs` + `DateTime.Now` per tick) at up to 250 Hz. `EstimatedOutputLatencyMs` is cached per engine for one second (`Engine/OutputLatencyCache`) — a rebuilt engine misses on its reference and the in-place `Reconfigure` invalidates; it used to be two P/Invokes per tick and per renderer frame. Consumers that touch Avalonia bindings must coalesce + post to the UI thread (see `Audio/Coordination/AudioPlaybackCoordinator`, through `IUiDispatcher`). `ProjectState.CurrentTimeMs` has an allocation-free hot-path setter — keep it that way.
- **The playhead follows the audio clock, unfiltered: `Engine/PlayheadInterpolator`, whose state is ONE immutable sample.** Each 250 Hz tick publishes the engine's `AudiblePosition` together with the host time it was true at, the render clock's stamp of that block boundary (`PlayheadReadback.ReadAudioClock` → `JuceAudioEngine.TryGetRenderClock`); `CurrentTimeMs` reads that sample + elapsed × speed, minus the output latency. No low-pass and no free-running animation, so it cannot lag or drift: every block re-anchors it. Without a render clock the tick stamps its own read time (off by at most one block, never drifting); a stalled device stops the extrapolation after `MaxExtrapolationMs`. Ticks serialize under the interpolator's own lock (never taken on an audio thread; `System.Threading.Timer` callbacks can overlap) and a tick with an older reading does not replace a newer one. **Every `Reset` (seek, pause, stop, load) moves `PlayheadInterpolator.Epoch`, and the last-reported position is `Engine/PlayheadFloor`, stamped with it (#309):** the tick reads the epoch BEFORE the native position and `TryTick` refuses a reading a seek overtook; `CurrentTimeMs` floors only within one epoch, and a read that extrapolated from a pre-seek sample reports the seek's target instead of writing the old position back. Seek, stop and pause go through `PlayheadReadback.Park` (interpolator before floor, `PlayheadFloorTests` pins it); a parked read returns the parked value, and the tick floors too, so Play holds the parked position until the song is heard (#1236). Pause parks where the playhead was DRAWN (`PauseAt`, lead included). The heard position is the song time the engine wrote one output latency ago, at the rates it was written at (`PlayheadInterpolator.ChangeSpeed` keeps the rate history, `TryReadAudible`), and the renderers' wall-ms lead becomes song ms through `IPlaybackTransport.AudibleSpanMs`, so a rate change bends the playhead instead of stepping it. The engine's `AudiblePosition` subtracts only the time stretcher's READY output (`available()`); the audio still inside Rubber Band comes over ABI v54 as `IJuceAudioSource.StretcherLatencySamples` (output samples at the rate the stretcher ran at), and the tick publishes `PlayheadReadback.EmittedMs` = audible minus that, converted at the speed line's rate at the block's host time (`PlayheadInterpolator.SpeedAt`), so the block in flight across a speed change uses the rate it was made at (#1239). The click scheduler and the MIDI preview anchor on the same emitted position. Pinned by `PlayheadInterpolatorTests`, `StretcherLatencyPlayheadTests` and `PausePlayheadContinuityTests` (ten simulated minutes on a 0.1 %-fast device clock stay within one frame).
- **`PositionChanged`/`CurrentTimeMs` are LATENCY-COMPENSATED — they report what the
  user is HEARING. Never schedule audio against them.** Anything that must land ON a
  point of the song (metronome, claps, count-in) has to aim at `RawPlayheadMs`, the
  UNcompensated position — the song time the engine is currently WRITING INTO the
  output buffer, one output latency ahead of the audible one. Use
  `TryScheduleClick(type, chartMs)` (ABI v26 `dca_engine_schedule_click` over the
  render clock): it places the voice in the same output samples as the note's own
  audio, so the two cross the identical device buffer and arrive together — the
  latency cancels, and a WRONG latency estimate cannot bias the result. Trigger-now
  (`PlayClap`/`PlayMetronomeTick`) is correct only where "now" is genuinely what the
  caller means (count-in, preview button); used on a chart crossing it is
  systematically one output latency LATE, which is the bug v0.18 fixed.
  Scheduling is cleared on seek/pause/stop/speed change — the render clock keeps
  running while the transport does not.
- The sandbox has one `VstSandboxSeat` context per seat. Host creation, lazy
  teardown and recovery replay are serialized by the shared `_vstGate`; the
  slot/desired-state maps use `_sandboxGate` only for short snapshots. A seat
  move awaits the old child's unload before the destination load. Recovery
  visits only the failed seat and validates the scheduled host under the VST
  gate. An explicit edit cancels obsolete recovery before replacing a dead
  host. Changed seats and missing desired slots participate in a chain edit;
  unchanged seats in recovery or after giving up remain untouched. Per-seat
  rejected/missing-file marks suppress load retries until that entry changes;
  transport failures remain retryable. Slot state is
  captured and handed to the destination before a move's unload, retained through
  health capture until desired ownership ends, and restored after load. A source
  that dies during unload cannot retain ownership or fail its move. Failures are
  aggregated after independent seat edits and cleanup. Group shutdown requests
  quit from all children before one shared bound. Engine swaps re-arm all surviving seat bridges
  synchronously and queue every child's prepare behind `_vstGate`.
- Engine/source/plugin mutation is serialized under `_gate`; VST load/unload is serialized by `_vstGate` off the UI thread. `_vstGate` is a `SemaphoreSlim`: the sandbox paths hold it across AWAITED pipe round trips (never a blocking wait — see the VST sandbox section of `audio-engine.md`); a Monitor is never held across an await. Never enumerate `_stems` outside `_gate` — snapshot under the lock and iterate the copy, so the lock is never held across a P/Invoke and `PositionChanged` is never raised with it held.
  **"Never across a P/Invoke" includes the SHORT ones that block the audio
  callback**, not only the multi-second opens: `dca_plugin_detach_from_input` is
  a wait-one-block barrier and at ABI v28 walks every seat. Six UI-thread
  members lock `_gate` and Play / Pause / Stop / SeekTo all reach it through
  `SnapshotStems()`, so tens of milliseconds there land between a click and the
  first frame, against a 150 ms budget. **`JuceAudioPlugin.Bypass`'s SETTER is
  one of those calls** — that is invisible at the call site, and it is how the
  Bypass button (`SetGuitarVstSlotBypass`) and the chain diff both came to run
  it under the lock in the one function whose phases 1b/1c had been extracted
  from it for exactly this reason. Collect the transition under the lock, apply
  it unlocked. `PlaybackGateHoldGuardTests` lints `.Bypass =` /
  `.AttachToInput(` / `.DetachFromInput(` inside a `lock (_gate)` block
  alongside the media opens.
  **…and the GETTER is not the app's intent.** Since the same wrapper audit
  `JuceAudioPlugin.Bypass` asks the engine instead of caching a flag, so it means
  "not in any seat's input chain" — a plugin loaded but never attached reads
  `true`. The app's own answer is `_guitarSlotBypass`, the twin of
  `_guitarSlotPlayer` and kept managed-side for the same reason: the two
  rehydration snapshots (engine rebuild, sandbox mode switch) and the chain
  differ all read it, and reading the property instead brought an ACTIVE plugin
  back bypassed after a device change while skipping a needed re-seat and
  emitting a phantom bypass op. `VstChainBypassIntentTests` lints that nothing in
  the service READS `.Bypass` off a plugin (assignments are the sanctioned write
  side) and that the intent map is maintained wherever the seat map is.
- **`_gate` is never held across a media OPEN.** `JuceAudioEngine.OpenFile`/
  `OpenMemory` spend 1–3 s inside JUCE's format readers — times 4–6 for a stem
  set — and six UI-thread members lock the same gate (`CurrentAudioPath`,
  `HasStems`, `LoadedStemNames`, the volume setters, and `SnapshotStems()`,
  which every one of `Play`/`Pause`/`Stop`/`SeekTo` calls first), so holding it
  across a decode froze the window for the whole load. `SwapMasterSource`,
  `LoadStemsCore` and `ReplaceEngineGated`'s song re-open all use the same phase
  split `ApplyGuitarVstChainCore` uses: **read state + detach under the lock,
  open UNLOCKED, publish under the lock.** Two things make the unlocked window
  safe and both are required: `_mediaLoadGate` (a separate lock only the
  background load paths take) serializes the master publishes and
  `_stemLoadGate` the stem-set ones (#960: kept apart so a project's stems open
  while its song decodes; `ReplaceEngine` holds both, media first,
  `StemLoadMediaGateTests`; the stem publish also takes `_mediaOperationGate`, so it
  never overlaps the master's Pause/Seek/Play `Activate`), and the publish step
  re-checks `ReferenceEquals(_engine, engine)` and DISCARDS what it opened if a
  device change replaced the engine mid-decode — a source belonging to a
  destroyed engine must never reach the mixer. Pinned by
  `PlaybackGateHoldGuardTests` (a source lint: the invariant is structural, and
  proving it at runtime would need a real device and a real multi-second
  decode). Engine create/destroy under `_gate` in `ReplaceEngineGated` stays —
  that path is the engine's exclusive owner by design.
  A temporary cancellable master load retains the previous source during the
  unlocked decode instead of detaching it. Publication checks cancellation
  under `_gate`; a cancelled request discards its decoded source and keeps the
  song. Its returned task cancels promptly while the native decoder unwinds
  off-thread, so leaving Results does not wait for a long decode.
  `LoadTemporaryAudioAsync` returns the owner generation synchronously. The pure
  `Engine/MediaSourceOwnership` owns queue, worker admission, decode settlement,
  publication, hand-back and rebuild decisions. `MediaSourceSwap` performs the
  returned actions; native decode stays outside the playback gate. All ownership
  transitions run under `_gate`, with no lock across an await. Requested identity,
  loaded identity, temporary owner and pending restoration are separate axes,
  covered by literal state/event rows in `MediaSourceOwnershipTests`.
  A published take retains logical ownership when engine teardown clears the
  native source. `TryRestoreAudioAsync` atomically registers hand-back against
  that logical owner before replacement-engine replay; an unpublished take cannot
  hand back. Its post-load seek rechecks ownership under the same gate. A newer
  explicit song request wins before its worker runs; the latest queued temporary
  request supersedes older take workers and blocks an earlier take's hand-back.
  A matching candidate settles on failure or cancellation, including cancellation
  before its worker starts; the previously published take can then hand back.
  Logical loaded identity survives native teardown; explicit FreeAudio settles it
  to the requested empty identity. Failure of an earlier ordinary decoder
  settles its identity to empty at the same generation, so an already queued take
  stays eligible. Pending restoration ends on publication or immediate empty
  hand-back; an explicit replacement clears it. `MediaLoadOrderingTests` reorders
  the actual request, swap, teardown and replay seams without clock assumptions.

- Dispose order in `JuceAudioPlaybackService.Dispose` is deliberate (stop sources → detach instrument → unload guitar chain → free audio → destroy engine): VST hosts crash if teardown interleaves with the audio thread. Don't reorder.
- The JuceSharp wrappers drain in-flight P/Invokes before destroying handles
  (`NativeHandleOwner`), so a position poll racing a dispose surfaces as
  `ObjectDisposedException` (caught), never a native crash. **This line was a
  SAFETY CLAIM that was false on three counts until 0.61** — read the caveats,
  because a reader who stops at the first sentence stops looking:
  - The drain used to give up after **2 s and free the handle anyway**, and the
    calls that legitimately run longer are the ones a user reaches (a modal ASIO
    control panel, a device `Reconfigure`, a cold VST3 scan at 25 s+). It now
    waits on the last `Release` and, on expiry, LOGS at Error and **leaks** the
    handle. A leak beats a use-after-free.
  - The drain is **PER-HANDLE**, and every child wrapper owns its own — so the
    engine's counter said nothing about a `dca_source_*` call in flight, and the
    4 ms position poll here was exactly that call. `JuceAudioEngine` now keeps a
    weak registry of its sources/plugins/MIDI inputs and drains them before
    `dca_engine_destroy`. Pinned by JuceSharp's `NativeHandleDrainTests` /
    `EngineChildDrainTests`.
  - **The DSP tone rig NOW participates in it** (2026-09-11, JuceSharp 0.8.x).
    It did not until then: `DotCharter.Services/Audio/Dsp/DspNativeInterop` held
    a bare `dca_engine*` from the unpinned `JuceAudioEngine.NativeHandle`
    (`TryPeek()`) and P/Invoked it through the app's OWN copy of the ABI
    (`DspNativeMethods.cs`, deleted), so its calls were invisible to the drain
    and it was safe only by the convention below. The wrapper now binds the rig
    (`JuceAudioEngine.GetDspChain(player)` → `JuceDspChain`/`JuceDspNode`), and
    every call there `Acquire`s the handle for its duration — so a rig call
    racing an engine dispose is a caught `ObjectDisposedException`, like every
    other child wrapper. `DspNativeInterop` is the one adapter;
    `Services/Audio/DspNativeBindingTests` fails the gate on any `DllImport` /
    `LibraryImport` of the audio library anywhere in `DotCharter.Services` or
    `DotCharter.UI`, so a second copy cannot come back.
    **The gate and the detach rule both STAY.** Pinning closes the window
    around a call that is IN FLIGHT; a call that has not started yet pins
    nothing, so `AttachEngine(null)` before `dca_engine_destroy` is still the
    barrier — and `_gate` is also what keeps the managed mirror coherent across
    a re-attach. Do not add a second caller that bypasses `JuceDspChainService`.
    **And that "every P/Invoke" was itself false until 0.62**:
    `ProcessOfflineBuffer` (the offline render path — the take re-amp then, the AI match `RigRenderer` now) was expression-bodied straight
    into `Safe(() => _native.ProcessBuffer(...))` with NO lock, over a
    non-volatile `EngineHandle` — so `AttachEngine(nint.Zero)` plus
    `dca_engine_destroy` could complete inside the interop's own
    null-check-then-call window. It holds `_gate` now (the caller renders in
    chunks, so the hold is one block, not the whole file), and the claim is
    mechanical rather than a convention: `Services/Audio/Dsp/DspChainGateHoldTests`
    fails the default gate on any `_native.` use outside a `lock (_gate)` body,
    with an INVERTED exemption list — the only members allowed out are the four
    static-catalogue ones (`Player`, `LoadCatalog`, `LoadValueLabels`,
    `LoadStep`), which take no engine handle, and each exemption carries a reason
    and is asserted to still name a member that exists.

