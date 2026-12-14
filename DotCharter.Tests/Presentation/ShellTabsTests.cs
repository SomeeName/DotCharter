using DotCharter.Presentation.Contracts.Shell;
using DotCharter.Presentation.Shared;

namespace DotCharter.Tests.Presentation;

/// <summary>The shell's tab indexes and destinations map both ways, so every destination lands on a tab that reports it.</summary>
public sealed class ShellTabsTests
{
    [Theory]
    [InlineData(ShellDestination.Home, ShellTabs.Home)]
    [InlineData(ShellDestination.Library, ShellTabs.Library)]
    [InlineData(ShellDestination.Chart, ShellTabs.Chart)]
    [InlineData(ShellDestination.Play, ShellTabs.Play)]
    [InlineData(ShellDestination.Settings, ShellTabs.Settings)]
    public void EachDestination_HasItsOwnTab_AndThatTabReportsIt(ShellDestination destination, int tab)
    {
        Assert.Equal(tab, ShellTabs.TabOf(destination));
        Assert.Equal(destination, ShellTabs.SurfaceOf(tab));
    }

    [Fact]
    public void TheTabsFollowTheWindowsTabHostOrder() =>
        Assert.Equal([0, 1, 2, 3, 4], [ShellTabs.Chart, ShellTabs.Library, ShellTabs.Settings, ShellTabs.Play, ShellTabs.Home]);

    [Fact]
    public void AnUnknownTab_CountsAsHome() => Assert.Equal(ShellDestination.Home, ShellTabs.SurfaceOf(99));
}
