using DotCharter.Presentation.Contracts.Shell;

namespace DotCharter.Presentation.Shared;

/// <summary>
///     The shell's top-level tabs: the index the window's tab host shows for each surface, and back. The two maps are
///     inverses of each other, so a destination always lands on the tab that reports it as the current surface.
/// </summary>
public static class ShellTabs
{
    public const int Chart = 0;
    public const int Library = 1;
    public const int Settings = 2;
    public const int Play = 3;
    public const int Home = 4;

    /// <summary>The surface a tab shows; an unknown index counts as Home.</summary>
    public static ShellDestination SurfaceOf(int tabIndex) => tabIndex switch
    {
        Chart => ShellDestination.Chart,
        Library => ShellDestination.Library,
        Settings => ShellDestination.Settings,
        Play => ShellDestination.Play,
        _ => ShellDestination.Home
    };

    /// <summary>The tab that shows a destination.</summary>
    public static int TabOf(ShellDestination destination) => destination switch
    {
        ShellDestination.Home => Home,
        ShellDestination.Library => Library,
        ShellDestination.Chart => Chart,
        ShellDestination.Play => Play,
        _ => Settings
    };
}
