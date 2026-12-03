namespace DotCharter.Services.Infrastructure.Configuration;

/// <summary>
///     The metronome and clap settings: whether gameplay ticks the beat or claps the
///     notes, and how loud each click plays. <see cref="AppConfig" /> derives from it,
///     so the JSON file keeps the same flat names.
/// </summary>
public class ClickConfig : FolderConfig
{
    /// <summary>Tick the metronome on every beat during Play Mode gameplay
    /// (measure downbeats accented). Driven off the existing playback tick path
    /// (AudioPlaybackCoordinator beat-crossing) — no extra timer.</summary>
    public bool GameplayMetronomeEnabled { get; set; }

    /// <summary>
    ///     Click on every CHARTED NOTE during a Play Mode run (the editor's "claps",
    ///     armed for gameplay). Distinct from the metronome, which clicks every BEAT.
    ///     <para>Scheduled sample-accurately on the RAW transport axis (ABI v26
    ///     <c>dca_engine_schedule_click</c>), so a clap is written into the same output
    ///     samples as its note's audio and the two arrive together. That is what makes
    ///     it a valid reference for hearing whether you are playing early or late —
    ///     a clap that is itself one output latency late would just teach you the
    ///     wrong timing.</para>
    /// </summary>
    public bool GameplayClapsEnabled { get; set; }

    /// <summary>Metronome level in percent, 0 (silent) to 100 (the built-in
    /// level). One level for the editor and gameplay: both play the same
    /// engine sound.</summary>
    public int MetronomeVolumePercent { get; set; } = 100;

    /// <summary>Clap level in percent, 0 (silent) to 100 (the built-in level).
    /// Shared by the editor and gameplay like <see cref="MetronomeVolumePercent" />.</summary>
    public int ClapVolumePercent { get; set; } = 100;
}
