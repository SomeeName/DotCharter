namespace DotCharter.Services.Session;

/// <summary>
///     The session's recent-projects list (File ▸ Open Recent): reads it from the
///     current app config, records opens and saves into it, and raises the change
///     signal. <see cref="ProjectSessionService" /> owns one and forwards its public
///     surface to it; the config itself still lives on the session.
/// </summary>
internal sealed class RecentProjectsTracker
{
    private readonly Func<AppConfig> _config;
    private readonly Action<Action<AppConfig>> _updateConfig;
    private readonly IAppLogger _logger;

    public RecentProjectsTracker(Func<AppConfig> config, Action<Action<AppConfig>> updateConfig, IAppLogger logger)
    {
        _config = config;
        _updateConfig = updateConfig;
        _logger = logger;
    }

    public event Action? Changed;

    public IReadOnlyList<RecentProjectEntry> Get() => RecentProjectsList.Prune(_config().RecentProjects);

    public IReadOnlyList<RecentProjectEntry> GetUnverified() => _config().RecentProjects.ToList();

    public Task<IReadOnlyList<RecentProjectEntry>> GetAsync()
    {
        // Snapshot on the CALLER's thread — the config's RecentProjects is mutated
        // by Record through the config service, and handing the live list to a
        // worker would race it.
        var snapshot = _config().RecentProjects.ToList();
        return Task.Run<IReadOnlyList<RecentProjectEntry>>(() => RecentProjectsList.Prune(snapshot));
    }

    /// <summary>
    ///     The ONE writer of the MRU list — called from the session's open funnel
    ///     (<see cref="ProjectSessionService.LoadFile" />) and its save funnel after
    ///     the project is safely applied/on disk. The path is user data, so it is
    ///     deliberately not logged here.
    /// </summary>
    public void Record(string projectPath, string? displayName)
    {
        try
        {
            // TouchLive, not Touch: a dead entry must not keep a Cap slot. Pruning
            // on the READ alone left them in the config, so the menu shrank as
            // projects were deleted and the trim then dropped a LIVE entry to make
            // room for the new one.
            _updateConfig(c => RecentProjectsList.TouchLive(
                c.RecentProjects, projectPath, displayName, DateTime.UtcNow));
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            // Cosmetic bookkeeping — never fail an open/save over it.
            _logger.Warning(AppLogCategory.Settings,
                "Could not record the recent-project entry", ex);
        }
    }

    /// <summary>Tells listeners the list changed under them, e.g. after the config was reloaded.</summary>
    public void RaiseChanged() => Changed?.Invoke();
}
