using DotCharter.Tone.Audio.Dsp;

namespace DotCharter.Services.Audio.Coordination;

/// <summary>
/// Digital drop-tune pedal, in semitones (negative = drop, 0 = bypass), one per SEAT.
/// Applied to the live input in front of detection, the FX chain and
/// monitoring; persisted so the virtual pedalboard survives restarts.
/// </summary>
/// <remarks>
///     <b>Per SEAT since ABI v31.</b> Until v31 the engine held ONE
///     shifter ahead of the per-player split, so on a couch with two guitars
///     in different tunings, dropping one dropped BOTH and the seat that did
///     not ask for it was detuned with nothing on screen saying so.
///     <para>
///         Only SEAT 0 is persisted. <c>AppConfig.InputPitchShiftSemis</c> is
///         one integer and the higher seats belong to a roster, not to the
///         install — writing them there would restore a second player's drop
///         tune onto a solo session. They live in
///         <c>PlayerInputRoutingState</c> for the run, which is what carries
///         them across an engine rebuild.
///     </para>
/// </remarks>
public sealed class DropTunePedals
{
    private readonly IAudioPlaybackService _audioService;
    private readonly IConfigurationService _configService;
    private readonly int[] _semisBySeat = new int[DspPlayers.MaxPlayers];

    public DropTunePedals(IAudioPlaybackService audioService, IConfigurationService configService)
    {
        _audioService = audioService;
        _configService = configService;

        // Drop-tune pedal: restore the persisted semitone shift and push it
        // into the engine (survives engine rebuilds via the service).
        // Seat 0 only: AppConfig carries one integer, and the higher seats are
        // session state rather than the install's (ABI v31).
        var seat0 = Math.Clamp(_configService.LoadAppConfig().InputPitchShiftSemis, -12, 0);
        _semisBySeat[0] = seat0;
        if (seat0 != 0)
            _audioService.InputPitchShiftSemitones = seat0;
    }

    /// <summary>
    ///     The seat every drop-tune edit lands on for <paramref name="player" />: 0 whenever
    ///     nothing has been selected or the seat is out of range, so no path can silently
    ///     detune a seat the roster does not have.
    /// </summary>
    public int ResolveSeat(int? player)
    {
        var seat = player ?? 0;
        return seat >= 0 && seat < _semisBySeat.Length ? seat : 0;
    }

    /// <summary>The pedal of <paramref name="seat" />, in semitones.</summary>
    public int Get(int seat) => _semisBySeat[ResolveSeat(seat)];

    /// <summary>Sets one seat's pedal; false (and nothing pushed or saved) when it does not change.</summary>
    public bool Set(int seat, int semitones)
    {
        seat = ResolveSeat(seat);
        // Down only: the engine's shifter cannot tune up (RigDropTuneViewModel).
        var clamped = Math.Clamp(semitones, -12, 0);
        if (_semisBySeat[seat] == clamped) return false;
        _semisBySeat[seat] = clamped;

        if (_audioService is IPlayerInputRouting routing)
        {
            routing.SetPlayerInputPitchShift(seat, clamped);
        }
        else if (seat == 0)
        {
            // No per-seat surface behind this implementation: seat 0 is the
            // only pedal there is, and the picker is not offered.
            _audioService.InputPitchShiftSemitones = clamped;
        }

        if (seat == 0)
        {
            var cfg = _configService.LoadAppConfig();
            cfg.InputPitchShiftSemis = clamped;
            _configService.SaveAppConfig(cfg);
        }

        return true;
    }
}
