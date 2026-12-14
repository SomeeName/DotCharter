namespace DotCharter.Services.Editing.Maintenance;

/// <summary>
///     Tempo map ▸ Start &amp; end ▸ Default start silence: the silence a new project gets at its start, an app setting.
///     The menu (<see cref="TempoMapMaintenance.SetDefaultStartSilence" />) and the MCP step both write it here.
/// </summary>
public static class DefaultStartSilence
{
    /// <summary>The longest silence the dialog takes, in seconds.</summary>
    public const double MaxSeconds = 600;

    /// <summary>Whether new projects are padded, and with how many seconds, as the settings hold it now.</summary>
    public static (bool Pad, double Seconds) Read(IConfigurationService settings)
    {
        var config = settings.LoadAppConfig();
        return (config.PadSilenceOnNewProject, config.LeadingSilenceSeconds);
    }

    /// <summary>Pads new projects with <paramref name="seconds" /> (never below 0) and returns the value written.</summary>
    public static double Write(IConfigurationService settings, double seconds, bool pad = true)
    {
        var config = settings.LoadAppConfig();
        var sanitized = Math.Max(0, seconds);
        config.PadSilenceOnNewProject = pad;
        config.LeadingSilenceSeconds = sanitized;
        settings.SaveAppConfig(config);
        return sanitized;
    }
}
