using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Services.Infrastructure;

/// <summary>
///     The test process is isolated from the user's real
///     <c>%APPDATA%\DotCharter</c> and <c>%LOCALAPPDATA%\DotCharter</c> from its
///     first line, and the guard turns any attempt to resolve them into an
///     exception. Nothing here creates, reads or writes anything under the real
///     folders: the guard throws before any file system call.
/// </summary>
public sealed class RealUserFolderGuardTests
{
    private static readonly string RealRoaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private static readonly string RealLocal = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    [Fact]
    public void TheProcess_IsIsolatedBeforeAnyTestRuns()
    {
        Assert.True(UserDataFolders.RealFoldersForbidden, "the test entry point must turn the guard on.");
        Assert.NotNull(TestProcessIsolation.DataRoot);
        Assert.Equal(UserDataFolders.Normalize(TestProcessIsolation.DataRoot),
            UserDataFolders.Normalize(Environment.GetEnvironmentVariable(UserDataFolders.DataRootVariable)));
        Assert.StartsWith(Path.GetFullPath(Path.GetTempPath()), TestProcessIsolation.DataRoot, StringComparison.OrdinalIgnoreCase);
        Assert.False(UserDataFolders.IsInsideRealAppFolder(TestProcessIsolation.DataRoot, RealRoaming, RealLocal));
    }

    [Fact]
    public void TheProductsPaths_LieUnderTheProcessRoot()
    {
        var root = UserDataFolders.Normalize(TestProcessIsolation.DataRoot)! + Path.DirectorySeparatorChar;

        // Read without the WritablePaths cache, which other classes override in parallel.
        foreach (var path in new[]
                 {
                     UserDataFolders.RoamingAppData, UserDataFolders.LocalAppData, WritablePaths.GetUserAppDir(),
                     WritablePaths.RedirectedConfigRoot()!, WritablePaths.RedirectedLogRoot()!,
                 })
        {
            Assert.StartsWith(root, path + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData(true, "DotCharter", "appconfig.json")]
    [InlineData(true, "DotCharter", "logs", "dotcharter.log")]
    [InlineData(true, "DotCharter RigLab", "appconfig.json")]
    [InlineData(true, "dotcharter")]
    [InlineData(false, "Temp", "DotCharter", "x")]
    [InlineData(false, "SomeoneElse", "DotCharter")]
    public void TheRule_CoversOnlyTheAppsOwnFolders(bool inside, params string[] parts)
    {
        foreach (var real in new[] { RealRoaming, RealLocal })
            Assert.Equal(inside, UserDataFolders.IsInsideRealAppFolder(Path.Combine([real, .. parts]), RealRoaming, RealLocal));
    }

    [Fact]
    public void TheRule_AllowsTheTempFolder() =>
        Assert.False(UserDataFolders.IsInsideRealAppFolder(Path.Combine(Path.GetTempPath(), "DotCharter"), RealRoaming, RealLocal));

    [Theory]
    [InlineData(Environment.SpecialFolder.ApplicationData)]
    [InlineData(Environment.SpecialFolder.LocalApplicationData)]
    public void TheGuard_RefusesAPathInARealFolder(Environment.SpecialFolder folder)
    {
        var real = Path.Combine(Environment.GetFolderPath(folder), "DotCharter", "appconfig.json");
        var error = Assert.Throws<InvalidOperationException>(() => UserDataFolders.GuardAgainstRealFolders(real));
        Assert.Contains(UserDataFolders.DataRootVariable, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheGuard_LetsAnIsolatedPathThrough()
    {
        var path = Path.Combine(TestProcessIsolation.DataRoot!, "Roaming", "DotCharter", "appconfig.json");
        Assert.Equal(path, UserDataFolders.GuardAgainstRealFolders(path));
    }

    [Theory]
    [InlineData(Environment.SpecialFolder.ApplicationData)]
    [InlineData(Environment.SpecialFolder.LocalApplicationData)]
    public void ResolvingAUserFolderWithNoDataRoot_Throws(Environment.SpecialFolder folder) =>
        Assert.Throws<InvalidOperationException>(() => UserDataFolders.Resolve(null, "Roaming", folder));

    [Fact]
    public void ADataRootInsideARealFolder_IsRefused() =>
        Assert.Throws<InvalidOperationException>(() =>
            UserDataFolders.Resolve(Path.Combine(RealRoaming, "DotCharter"), UserDataFolders.RoamingFolderName,
                Environment.SpecialFolder.ApplicationData));

    /// <summary>The logger's file sink: an absolute log path in the real folder is refused before its folder is made.</summary>
    [Fact]
    public void AnAbsoluteLogPathInARealFolder_IsRefused() =>
        Assert.Throws<InvalidOperationException>(() =>
            WritablePaths.ResolveLogFile(Path.Combine(RealRoaming, "DotCharter", "logs", "dotcharter.log")));
}
