using DotCharter.Services.State;

namespace DotCharter.Services.Editing.ChordShapes;

/// <summary>
///     The chord-naming settings the editor and the importers read: whether new chords get a name, how double
///     stops and styles are spelled, which chart an arrangement belongs to, and whether only the first chord of a
///     hand shape shows its name. The app registers one that reads its live config; a test passes its own.
/// </summary>
public interface IChordNamingPolicy
{
    /// <summary>"Name new chords automatically".</summary>
    bool AutomaticNaming { get; }

    /// <summary>The double-stop naming policy shared by automatic naming and export.</summary>
    DoubleStopNameOptions DoubleStops { get; }

    /// <summary>How a chord name is spelled.</summary>
    ChordNamingStyle Style { get; }

    /// <summary>"Name only the first chord of a hand shape".</summary>
    bool NameOnlyFirstChordInHandShape { get; }

    /// <summary>The open project's chart when it holds <paramref name="arrangement" />; otherwise null.</summary>
    ChartData? ProjectChartOf(Arrangement arrangement);
}

/// <summary>A fixed policy: the defaults, or whatever a test sets. Nothing in the app uses it.</summary>
public sealed class FixedChordNamingPolicy : IChordNamingPolicy
{
    /// <summary>Naming on, EOF style, first-chord-only on.</summary>
    public static FixedChordNamingPolicy Default { get; } = new();

    public bool AutomaticNaming { get; init; } = true;
    public DoubleStopNameOptions DoubleStops { get; init; } = DoubleStopNameOptions.Default;
    public ChordNamingStyle Style { get; init; } = ChordNamingStyle.Eof;
    public bool NameOnlyFirstChordInHandShape { get; init; } = true;

    public ChartData? ProjectChartOf(Arrangement arrangement) => null;
}

/// <summary>The app's policy: every answer is read from the live config (cached) and the open project.</summary>
public sealed class ConfigChordNamingPolicy(IConfigurationService config, ProjectState? state = null) : IChordNamingPolicy
{
    public bool AutomaticNaming => config.LoadAppConfig().AutoNameNewChords;
    public DoubleStopNameOptions DoubleStops => NewChordNames.OptionsFor(config.LoadAppConfig());
    public ChordNamingStyle Style => config.LoadAppConfig().ChordNamingStyle;
    public bool NameOnlyFirstChordInHandShape => config.LoadAppConfig().NameOnlyFirstChordInHandShape;

    public ChartData? ProjectChartOf(Arrangement arrangement) =>
        state?.ActiveProject is { } project && project.Arrangements.Contains(arrangement) ? project.Chart : null;
}
