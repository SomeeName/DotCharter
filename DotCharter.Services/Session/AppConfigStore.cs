
namespace DotCharter.Services.Session;

/// <summary>
///     The app configuration the session works from: the loaded <see cref="AppConfig" />, its
///     load and save, the atomic mutate-and-persist the save and load paths use, and the
///     recent-projects list kept on it. Split out of <see cref="ProjectSessionService" />
///    , which forwards the public members.
/// </summary>
public sealed class AppConfigStore
{
    private readonly IConfigurationService _configService;
    private readonly IAppLogger _logger;

    public AppConfigStore(IConfigurationService configService, IAppLogger logger)
    {
        _configService = configService;
        _logger = logger;
        RecentProjects = new RecentProjectsTracker(() => AppConfig, Update, logger);
    }

    public AppConfig AppConfig { get; private set; } = new();

    internal RecentProjectsTracker RecentProjects { get; }

    public void Load()
    {
        AppConfig = _configService.LoadAppConfig();
        _logger.ReloadSettings();
        _logger.Info(AppLogCategory.Settings,
            $"Application configuration loaded. Logging console={AppConfig.EnableConsoleLogging}, file={AppConfig.EnableFileLogging}, coalesce={AppConfig.CoalesceRepeatedLogs}, rotate={AppConfig.RotateLogFiles}, path='{AppConfig.LogFilePath}', categories={AppConfig.EnabledLogCategories}.");
        // The recent list just changed under anyone who read it before the load. The
        // File menu is built with the shell, before Initialize loads the config, so
        // without this it showed the empty default list until something was opened or
        // saved: a startup reload that failed (last project moved or renamed) left
        // Open Recent greyed out for the whole run.
        RecentProjects.RaiseChanged();
    }

    public void Save()
    {
        _configService.SaveAppConfig(AppConfig);
        _logger.ReloadSettings();
        _logger.Info(AppLogCategory.Settings,
            $"Application configuration saved. LastProjectPath='{AppConfig.LastProjectPath}'.");
    }

    /// <summary>
    ///     Mutate + persist <see cref="AppConfig" /> atomically under the
    ///     configuration service's lock (<see cref="IConfigurationService.Update" />).
    ///     Used by the save/load paths, whose continuation resumes off a
    ///     <c>Task.Run</c>, so the write can't race a background collection
    ///     mutation serializing the same shared config elsewhere.
    /// </summary>
    public void Update(Action<AppConfig> mutate)
    {
        _configService.Update(mutate);
        AppConfig = _configService.LoadAppConfig();
        _logger.ReloadSettings();
        _logger.Info(AppLogCategory.Settings,
            $"Application configuration saved. LastProjectPath='{AppConfig.LastProjectPath}'.");
    }
}
