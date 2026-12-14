namespace DotCharter.McpBridge;

/// <summary>
///     Frees <c>app\DotCharter.McpBridge.exe</c> for an update while the bridge waits for the app to
///     come back. A running exe cannot be overwritten but can be renamed, so the running file moves
///     to <c>DotCharter.McpBridge.exe.&lt;pid&gt;.old</c> and a copy takes its name: the updater then
///     replaces the copy like any other file. The next bridge to start deletes the old files whose
///     bridge has exited.
/// </summary>
internal static class BridgeExeRelease
{
    private const string OldSuffix = ".old";

    /// <summary>
    ///     Renames the running exe aside and puts a copy in its place. Only inside a split install
    ///     (an <c>app</c> folder with <c>DotCharter.exe</c> above it); a dev build or a test folder is
    ///     left alone. Returns the renamed path, or null when nothing was moved.
    /// </summary>
    public static string? MoveAside(string? exePath, int processId, TextWriter log)
    {
        if (!IsInstalled(exePath)) return null;
        var aside = $"{exePath}.{processId}{OldSuffix}";
        var copy = $"{exePath}.{processId}.copy";
        try
        {
            // The copy is whole before it takes the name, so the name is never a half-written file.
            File.Copy(exePath!, copy, overwrite: true);
            File.Move(exePath!, aside, overwrite: true);
            try
            {
                File.Move(copy, exePath!);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Never leave the install without its bridge: put the original name back.
                File.Move(aside, exePath!);
                throw;
            }

            return aside;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.WriteLine("DotCharter MCP bridge: could not free its exe for an update: " + e.Message);
            return null;
        }
    }

    /// <summary>Deletes the renamed exes of bridges that have exited (a running one refuses the delete).</summary>
    public static void DeleteLeftovers(string? exePath)
    {
        if (!IsInstalled(exePath)) return;
        var folder = Path.GetDirectoryName(exePath)!;
        foreach (var old in Directory.EnumerateFiles(folder, Path.GetFileName(exePath) + ".*" + OldSuffix))
        {
            try
            {
                File.Delete(old);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Its bridge still runs; a later start deletes it.
            }
        }
    }

    /// <summary>True for an exe in an <c>app</c> folder with <c>DotCharter.exe</c> beside that folder.</summary>
    internal static bool IsInstalled(string? exePath)
    {
        var folder = Path.GetDirectoryName(exePath);
        if (string.IsNullOrEmpty(folder) || !string.Equals(Path.GetFileName(folder), "app", StringComparison.OrdinalIgnoreCase)) return false;
        var root = Path.GetDirectoryName(folder);
        return root is not null && File.Exists(Path.Combine(root, "DotCharter.exe")) && File.Exists(exePath);
    }
}
