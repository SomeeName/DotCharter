// A Play Mode run's changes to the transport, judging, highway, stems and tone rig: snapshot once per run chain, apply, restore once.

using DotCharter.Services.State;

namespace DotCharter.Presentation.Screens.PlayMode;

/// <summary>
///     Retry, Restart and a refused start reach <see cref="Apply" /> again while the
///     previous run's values are still applied. A fresh snapshot then would record the
///     run's own values as "before" and make "just for this playthrough" permanent, so
///     the snapshot is taken only while nothing is applied and <see cref="Restore" />
///     is the one place a chain ends. A null transport (headless hosts) applies nothing.
/// </summary>
public sealed class RunSideEffects(
    IRunTransport? transport,
    IRunJudgeTranspose? judge,
    IRunBackingMutes mutes,
    ProjectState projectState,
    Action endToneRun)
{
    private int _preRunPitchShift;
    private double _preRunSongPitchShift;
    private double _preRunSpeed = 1.0;
    private double _preRunScrollSpeed;

    // Keyed on what the CHAIN applied, not the drop tuner's switch: Get Ready reloads
    // that on every song pick, so keying on it would strand the input pitch-shifted.
    private bool _appliedPitchShift;
    private bool _appliedSongTranspose;

    public bool IsApplied { get; private set; }

    public void Apply(RunAudioSettings run)
    {
        if (transport == null) return;

        if (!IsApplied)
        {
            _preRunPitchShift = transport.InputPitchShiftSemis;
            _preRunSongPitchShift = transport.PitchShift;
            _preRunSpeed = transport.PlaybackSpeed;
            _preRunScrollSpeed = projectState.HighwayScrollSpeed;
            IsApplied = true;
        }

        // Down only: the engine silently ignores a shift above standard.
        if (run.Pitch.DropSemitones < 0)
        {
            transport.InputPitchShiftSemis = run.Pitch.DropSemitones;
            _appliedPitchShift = true;
        }

        judge?.TransposeSemitones = run.Pitch.TransposeSemitones;
        if (run.Pitch.TransposeSemitones != 0)
        {
            transport.PitchShift = run.Pitch.TransposeSemitones;
            _appliedSongTranspose = true;
        }
        else if (_appliedSongTranspose)
        {
            transport.PitchShift = _preRunSongPitchShift;
        }

        transport.PlaybackSpeed = run.PlaybackSpeed;
        projectState.HighwayScrollSpeed = run.ScrollSpeed;
        transport.GameplayMetronomeActive = run.Metronome;
        transport.GameplayClapsActive = run.Claps;
        mutes.ApplyMutes(run.MuteMyInstrument, run.Arrangement);
    }

    public void Restore()
    {
        var hadRunSideEffects = IsApplied;
        IsApplied = false;
        var appliedPitchShift = _appliedPitchShift;
        _appliedPitchShift = false;
        var appliedSongTranspose = _appliedSongTranspose;
        _appliedSongTranspose = false;

        // The stems and the rig are handed back on every call: both are idempotent.
        judge?.TransposeSemitones = 0;
        mutes.RestoreMutes();
        endToneRun();
        // Ahead of the transport guard: the scroll speed is ProjectState, not transport state.
        if (hadRunSideEffects) projectState.HighwayScrollSpeed = _preRunScrollSpeed;

        if (transport == null || !hadRunSideEffects) return;
        if (appliedPitchShift) transport.InputPitchShiftSemis = _preRunPitchShift;
        if (appliedSongTranspose) transport.PitchShift = _preRunSongPitchShift;
        transport.PlaybackSpeed = _preRunSpeed;
        transport.GameplayMetronomeActive = false;
        transport.GameplayClapsActive = false;
    }
}
