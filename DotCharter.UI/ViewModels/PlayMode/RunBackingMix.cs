using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.UI.ViewModels.PlayMode;

/// <summary>
///     The backing mix a run plays against: which separated stems stand in for
///     the player's own part, the run-scoped mutes on them, and arming the
///     dynamic duck/swell follower. A plain class with no Avalonia in it;
///     <see cref="PlayModeViewModel" /> keeps the player's two standing
///     preferences (<c>MuteMyInstrument</c>, <c>DynamicStemMix</c>) and calls in
///     when a run starts and ends.
/// </summary>
public sealed class RunBackingMix : IRunBackingMutes
{
    private readonly IReadOnlyList<StemTrackViewModel>? _tracks;
    private readonly StemDuckFollower _duck;
    private readonly IAppLogger _logger;
    private readonly List<StemTrackViewModel> _mutedForRun = [];

    /// <param name="tracks">The stem mixer's live track list, or null when there is no mixer.</param>
    /// <param name="duck">The duck-on-miss / swell-on-streak follower.</param>
    /// <param name="logger">Names the stems a run muted.</param>
    public RunBackingMix(IReadOnlyList<StemTrackViewModel>? tracks, StemDuckFollower duck, IAppLogger logger)
    {
        _tracks = tracks;
        _duck = duck;
        _logger = logger;
    }

    /// <summary>The stems this run muted, in the order it muted them.</summary>
    public IReadOnlyList<StemTrackViewModel> MutedForRun => _mutedForRun;

    /// <summary>A bass PART — the Bass path, or a 5/6-string bass charted on
    /// a guitar path at A220 — plays against the bass stem.</summary>
    private static bool IsBassPart(Arrangement? arrangement) =>
        arrangement != null && ArrangementInstrument.IsBassPart(arrangement);

    /// <summary>The stems standing in for the instrument the player is playing —
    /// guitar on a 6-stem split, "other" on 4-stem (guitar is folded there), bass
    /// for a bass arrangement; with Guitar roles on the guitar is TWO stems,
    /// Lead and Rhythm, and both are followed. Mirrors
    /// <see cref="ApplyMutes"/>'s target rule, which already matches
    /// every stem whose name contains the target; empty when the song has no stems.</summary>
    public IReadOnlyList<StemTrackViewModel> ResolveInstrumentStems(Arrangement? arrangement)
    {
        if (_tracks == null) return [];
        var tracks = _tracks.Where(t => !t.IsMasterMix).ToList();
        if (tracks.Count == 0) return [];

        var isBass = IsBassPart(arrangement);
        string target;
        if (isBass) target = "bass";
        else if (tracks.Any(t => t.Name.Contains("guitar", StringComparison.OrdinalIgnoreCase)))
            target = "guitar";
        else target = "other";

        return tracks.Where(t => t.Name.Contains(target, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>
    ///     Silences the recorded player of YOUR part for the run, so you hear the band
    ///     and not the guitarist you are trying to replace.
    /// </summary>
    /// <remarks>
    ///     Stem naming is the demucs model's, and the two models differ in a way that
    ///     matters: <c>htdemucs-6s</c> separates a real <c>guitar</c> stem, while
    ///     <c>htdemucs-4s</c> has no guitar at all — the guitar is folded into
    ///     <c>other</c>. So on 6-stem we mute ONLY <c>guitar</c>; the previous code
    ///     muted <c>guitar</c> AND <c>other</c>, which also killed the keys, synths and
    ///     strings that 6-stem correctly separated out.
    ///     <para>
    ///         On 4-stem, muting <c>other</c> is the best available answer and it does
    ///         take the keys with it. That is the model's coarseness, not a bug — the
    ///         fix is to separate with 6-stem.
    ///     </para>
    ///     <para>
    ///         Mutes are RUN-SCOPED (<see cref="StemTrackViewModel.SetMutedForRun" />):
    ///         they must not write the domain <c>Stem.Muted</c> flag, which is
    ///         serialized into the .dcproj. Writing it would mean a crash mid-run left the
    ///         stem permanently muted in the saved project.
    ///     </para>
    /// </remarks>
    public void ApplyMutes(bool muteMyInstrument, Arrangement? arrangement)
    {
        RestoreMutes();
        if (!muteMyInstrument || _tracks == null) return;

        // Resolve the model's instrument before excluding deliberate mutes:
        // a muted guitar still means this is a six-stem split.
        foreach (var track in ResolveInstrumentStems(arrangement))
        {
            if (track.IsMuted) continue;
            track.SetMutedForRun(true);
            _mutedForRun.Add(track);
        }

        if (_mutedForRun.Count > 0)
        {
            _logger.Info(AppLogCategory.Audio,
                $"Backing mix: muted [{string.Join(", ", _mutedForRun.Select(t => t.Name))}] for this run.");
        }
    }

    /// <summary>Undoes <see cref="ApplyMutes" />.</summary>
    public void RestoreMutes()
    {
        foreach (var track in _mutedForRun)
        {
            track.SetMutedForRun(false);
            // The mute cleared the UI solo flag but deliberately left the project's
            // alone — put the two back in step.
            track.RestoreSoloFromProject();
        }

        _mutedForRun.Clear();
    }

    /// <summary>Arms the dynamic-mix follower for the current run: resolves the
    /// player's stem and points the follower at it. No-op when the feature is off,
    /// the player muted their own instrument (nothing audible to duck), there is
    /// no live run to read a streak from, or the song has no separated stems.</summary>
    public void StartDuck(bool dynamicMix, bool muteMyInstrument, Arrangement? arrangement, Func<int>? streak)
    {
        if (!dynamicMix || muteMyInstrument || streak == null) return;
        var stems = ResolveInstrumentStems(arrangement);
        if (stems.Count == 0) return;
        _duck.Start(stems.Select(s => (s.Name, (Func<double>)(() => s.VolumeLinear))).ToList(), streak);
    }

    /// <summary>Gives the player's stem back its own level.</summary>
    public void StopDuck() => _duck.Stop();

    /// <summary>True while the follower is moving a stem's level.</summary>
    public bool IsDucking => _duck.IsActive;
}
