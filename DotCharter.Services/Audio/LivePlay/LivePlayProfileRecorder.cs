// LivePlayProfileRecorder: what a Live Play run reads from and writes to the practice profile - the profile keys, the loaded profile and the recorded session.

using DotCharter.Services.State;

namespace DotCharter.Services.Audio.LivePlay;

/// <summary>
///     The practice-profile half of a Live Play run: derives the store keys for the
///     active song and arrangement, loads the arrangement's profile at run start and
///     records the finished session under the same keys. Publishing the bests to the
///     HUD stays with the view model. The key derivations are <c>static</c> because
///     every reader of a best has to use the same key the writer does.
/// </summary>
public sealed class LivePlayProfileRecorder(IPracticeProfileService profiles, ProjectState projectState)
{
    /// <summary>The song key of the current run (empty before the first load).</summary>
    public string SongKey { get; private set; } = string.Empty;

    /// <summary>The arrangement key of the current run (empty before the first load).</summary>
    public string ArrangementKey { get; private set; } = string.Empty;

    /// <summary>
    ///     The practice store's song key. Project path first (own charts), then
    ///     the stable PSARC identity set by the song browser — PSARC loads have
    ///     no path, and keying them all as "untitled" would merge every library
    ///     song's bests.
    ///     <para><b>Public because reading a best has to use the same key writing
    ///     one does.</b> The Get Ready screen's per-path personal best is looked
    ///     up through this pair; a second copy of the rule would report every
    ///     path as unplayed the moment either half drifted, which is
    ///     indistinguishable from a genuinely new song.</para>
    /// </summary>
    public static string SongKeyFor(string? projectPath, string? songIdentity) =>
        !string.IsNullOrEmpty(projectPath)
            ? projectPath
            : !string.IsNullOrEmpty(songIdentity)
                ? songIdentity
                : "untitled";

    /// <inheritdoc cref="SongKeyFor" />
    public static string ArrangementKeyFor(Arrangement arrangement) =>
        $"{arrangement.ArrangementType}:{arrangement.Name}";

    /// <summary>Takes the keys for <paramref name="arrangement" /> of the open song and
    /// returns its stored profile.</summary>
    public PracticeArrangementProfile Load(Arrangement arrangement, PracticeRunIdentity run)
    {
        // Project path first (own charts), then the stable PSARC identity
        // set by the song browser — PSARC loads have no path, and keying
        // them all as "untitled" would merge every library song's bests.
        SongKey = SongKeyFor(projectState.CurrentProjectPath, projectState.CurrentSongIdentity);
        ArrangementKey = ArrangementKeyFor(arrangement);
        return profiles.GetProfile(SongKey, ArrangementKey, run);
    }

    /// <summary>Records a finished session under the run's keys and returns the updated
    /// profile; null when nothing was judged or no profile was loaded.</summary>
    public PracticeArrangementProfile? Record(LivePlaySessionResult result, IReadOnlyList<SectionResult>? sections,
        IReadOnlyList<PhraseMasteryOutcome> phraseOutcomes, IReadOnlyList<TechniqueResult> techniques,
        double? chartDifficulty, bool failed, PracticeRunIdentity run)
    {
        if (result.Hits + result.Misses == 0 || string.IsNullOrEmpty(SongKey)) return null;
        return profiles.Record(SongKey, ArrangementKey, result, SongDisplayName(), phraseOutcomes, sections,
            techniques, chartDifficulty, failed: failed, run: run);
    }

    /// <summary>"Artist - Title" for the stats/leaderboard pages — the store
    /// key (path / psarc id) is not fit for display.</summary>
    public string? SongDisplayName()
    {
        var chart = projectState.ActiveProject?.Chart;
        if (chart == null) return null;
        var title = chart.SongName?.Trim();
        var artist = chart.Artist?.Trim();
        if (string.IsNullOrEmpty(title)) return null;
        return string.IsNullOrEmpty(artist) || artist == "Unknown Artist" ? title : $"{artist} - {title}";
    }
}
