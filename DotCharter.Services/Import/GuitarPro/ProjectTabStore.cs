using System.IO.Compression;

namespace DotCharter.Services.Import.GuitarPro;

/// <summary>What storing a file would do: its size, whether the embedded audio would be left out, and whether it is still too big to store unasked.</summary>
public sealed record TabStorePlan(long Bytes, long BytesToStore, bool StripsAudio, bool NeedsConfirm);

/// <summary>A stored version and the entry it belongs to.</summary>
public sealed record TabStoreResult(StoredTab Tab, StoredTabVersion Version);

/// <summary>A tab file to read, and whether it is the project's own copy.</summary>
public sealed record ResolvedTab(string Path, bool IsStored, StoredTab? Tab, StoredTabVersion? Version);

/// <summary>
///     Keeps copies of the Guitar Pro files a project was imported from, under the project's own
///     <c>.dotcharter/tabs/&lt;id&gt;/</c> folder. One entry per source file; each import of that file adds a version; the
///     newest <see cref="MaxVersions" /> stay. Only files inside that folder are ever deleted.
/// </summary>
public static class ProjectTabStore
{
    public const int MaxVersions = 5;
    public const long ConfirmBytes = 50L * 1024 * 1024;
    public const string FolderName = "tabs";

    private static readonly string[] AudioExtensions = [".mp3", ".wav", ".ogg", ".flac", ".m4a", ".aac", ".wma", ".opus"];

    /// <summary>
    ///     The folder every tab lives in. A project with no saved place keeps its copies in a temp folder
    ///     (<see cref="PendingDirectory" />); the first save moves them (<see cref="CopyTo" />).
    /// </summary>
    public static string TabsDirectory(string projectPath) =>
        string.IsNullOrWhiteSpace(projectPath)
            ? PendingDirectory
            : Path.Combine(ProjectFolderLayout.ProjectDirectory(projectPath), ProjectFolderLayout.MetadataFolderName, FolderName);

    /// <summary>Where the tabs of a project that was never saved wait: the temp folder, one subfolder per tab id.</summary>
    public static string PendingDirectory { get; } = Path.Combine(Path.GetTempPath(), "DotCharter", "pending-tabs");

    /// <summary>
    ///     Copies every stored file of <paramref name="project" /> from one project's tab folder to another's (Save As, or the
    ///     first save of a project that was never saved). Returns the files it created, so a save that fails can take them back.
    ///     Nothing is copied when both are the same folder; a file the destination already has is left alone.
    /// </summary>
    public static IReadOnlyList<string> CopyTo(ChartProject project, string fromProjectPath, string toProjectPath)
    {
        var from = TabsDirectory(fromProjectPath);
        var to = TabsDirectory(toProjectPath);
        var created = new List<string>();
        if (string.Equals(Path.GetFullPath(from).TrimEnd('\\', '/'), Path.GetFullPath(to).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            return created;
        foreach (var version in project.StoredTabs.SelectMany(t => t.Versions))
        {
            if (Within(from, version.File) is not { } source || Within(to, version.File) is not { } target ||
                !File.Exists(source) || File.Exists(target))
            {
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target);
            created.Add(target);
        }

        return created;
    }

    /// <summary>Sizes the copy: a zip-based file (.gp) over <see cref="ConfirmBytes" /> is stored without its embedded audio.</summary>
    public static TabStorePlan Plan(string source)
    {
        var bytes = new FileInfo(source).Length;
        if (bytes <= ConfirmBytes) return new TabStorePlan(bytes, bytes, false, false);
        var stripped = StrippedSize(source);
        return stripped is { } size
            ? new TabStorePlan(bytes, size, true, size > ConfirmBytes)
            : new TabStorePlan(bytes, bytes, false, true);
    }

    /// <summary>The plan for a file, or null when it cannot be read (the size is only a hint).</summary>
    public static TabStorePlan? TryPlan(string source)
    {
        try
        {
            return File.Exists(source) ? Plan(source) : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    ///     Copies <paramref name="source" /> into the project's tab folder as a new version of its entry and prunes past
    ///     <see cref="MaxVersions" />. Null when nothing was stored: the project has no saved place, the file is gone, or it is
    ///     too big and <paramref name="allowLarge" /> is false.
    /// </summary>
    public static TabStoreResult? Store(ChartProject project, string projectPath, string source, DateTime nowUtc, bool allowLarge = false,
        string? intoTabId = null)
    {
        var root = TabsDirectory(projectPath);
        if (string.IsNullOrWhiteSpace(source) || !File.Exists(source)) return null;
        var plan = Plan(source);
        if (plan.NeedsConfirm && !allowLarge) return null;

        var full = Path.GetFullPath(source);
        var tab = (intoTabId == null ? null : project.StoredTabs.FirstOrDefault(t => t.Id == intoTabId))
                  ?? project.StoredTabs.FirstOrDefault(t => string.Equals(t.SourcePath, full, StringComparison.OrdinalIgnoreCase))
                  ?? project.StoredTabs.FirstOrDefault(t => string.Equals(t.FileName, Path.GetFileName(full), StringComparison.OrdinalIgnoreCase));
        var isNew = tab == null;
        tab ??= new StoredTab { Id = Guid.NewGuid().ToString("N")[..8] };
        var number = (tab.Versions.Count == 0 ? 0 : tab.Versions.Max(v => v.Number)) + 1;
        var relative = $"{tab.Id}/{nowUtc:yyyy-MM-dd_HHmmss}_v{number}{Path.GetExtension(full).ToLowerInvariant()}";
        var target = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (plan.StripsAudio) WriteWithoutAudio(full, target);
        else File.Copy(full, target, overwrite: true);

        var version = new StoredTabVersion(number, relative, nowUtc, new FileInfo(target).Length, plan.StripsAudio);
        tab.SourcePath = full;
        tab.Versions.Add(version);
        if (isNew) project.StoredTabs.Add(tab);
        Prune(tab, root);
        return new TabStoreResult(tab, version);
    }

    /// <summary>Deletes the waiting copies of a project's tabs from the temp folder once they live in the project.</summary>
    public static void ClearPending(ChartProject project)
    {
        foreach (var tab in project.StoredTabs)
        {
            if (Within(PendingDirectory, tab.Id) is not { } folder) continue;
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
            catch (IOException) { /* Left in temp; harmless. */ }
            catch (UnauthorizedAccessException) { /* Same. */ }
        }
    }

    /// <summary>The stored version a file inside the tab folder is, when it is one (a re-import that reads the project's own copy).</summary>
    public static TabStoreResult? FindStored(ChartProject project, string projectPath, string file)
    {
        var root = TabsDirectory(projectPath);
        if (string.IsNullOrWhiteSpace(file)) return null;
        var full = Path.GetFullPath(file);
        foreach (var tab in project.StoredTabs)
        {
            foreach (var version in tab.Versions)
            {
                if (string.Equals(Within(root, version.File), full, StringComparison.OrdinalIgnoreCase)) return new TabStoreResult(tab, version);
            }
        }

        return null;
    }

    /// <summary>Points the arrangement at a version and track; an earlier link of the same arrangement goes.</summary>
    public static void Link(ChartProject project, Arrangement arrangement, TabStoreResult stored, int trackId, string trackName)
    {
        var id = EnsureId(arrangement);
        project.TabLinks.RemoveAll(l => l.ArrangementId == id);
        project.TabLinks.Add(new TabLink(id, stored.Tab.Id, stored.Version.Number, trackId, trackName));
    }

    /// <summary>The arrangement's stable id; one is made and kept the first time something links to it.</summary>
    public static string EnsureId(Arrangement arrangement)
    {
        if (arrangement.Id.Length == 0) arrangement.Id = Guid.NewGuid().ToString("N");
        return arrangement.Id;
    }

    /// <summary>The link of an arrangement, or null when it has none (an arrangement with no id has none).</summary>
    public static TabLink? LinkOf(ChartProject project, Arrangement? arrangement) =>
        arrangement == null || arrangement.Id.Length == 0 ? null : project.TabLinks.FirstOrDefault(l => l.ArrangementId == arrangement.Id);

    /// <summary>The file an arrangement's link points at (or the newest stored tab when none is named); null when the project stored nothing readable.</summary>
    public static ResolvedTab? Resolve(ChartProject project, string projectPath, Arrangement? arrangement)
    {
        var root = TabsDirectory(projectPath);
        if (project.StoredTabs.Count == 0) return null;
        var link = LinkOf(project, arrangement);
        var tab = (link == null ? null : project.StoredTabs.FirstOrDefault(t => t.Id == link.TabId))
                  ?? (arrangement == null ? project.StoredTabs.MaxBy(t => t.Newest?.ImportedUtc ?? DateTime.MinValue) : null);
        if (tab == null) return null;

        // The linked version, else the newest one (the linked one was pruned).
        var version = (link == null ? null : tab.Versions.FirstOrDefault(v => v.Number == link.Version)) ?? tab.Newest;
        return version != null && Within(root, version.File) is { } path && File.Exists(path) ? new ResolvedTab(path, true, tab, version) : null;
    }

    /// <summary>The newest stored version of the entry that holds <paramref name="arrangement" />'s link; null when none is stored.</summary>
    public static ResolvedTab? ResolveNewest(ChartProject project, string projectPath, Arrangement arrangement)
    {
        var root = TabsDirectory(projectPath);
        var link = LinkOf(project, arrangement);
        var tab = link == null ? null : project.StoredTabs.FirstOrDefault(t => t.Id == link.TabId);
        if (tab?.Newest is not { } newest || Within(root, newest.File) is not { } path || !File.Exists(path)) return null;
        return new ResolvedTab(path, true, tab, newest);
    }

    /// <summary>Arrangements other than <paramref name="except" /> that still read an older version of the tab.</summary>
    public static IReadOnlyList<TabLink> OnOlderVersion(ChartProject project, string tabId, int newest, Arrangement except) =>
        [.. project.TabLinks.Where(l => l.TabId == tabId && l.Version < newest && l.ArrangementId != except.Id &&
                                        project.Arrangements.Any(a => a.Id == l.ArrangementId))];

    /// <summary>Deletes every version of the entry except the newest and the ones an arrangement is linked to; returns how many went.</summary>
    public static int DeleteOldVersions(ChartProject project, string projectPath, string tabId)
    {
        var root = TabsDirectory(projectPath);
        var tab = project.StoredTabs.FirstOrDefault(t => t.Id == tabId);
        if (tab == null) return 0;
        var keep = project.TabLinks.Where(l => l.TabId == tabId).Select(l => l.Version).Append(tab.Newest?.Number ?? 0).ToHashSet();
        var old = tab.Versions.Where(v => !keep.Contains(v.Number)).ToList();
        foreach (var version in old) Remove(tab, version, root);
        return old.Count;
    }

    private static void Prune(StoredTab tab, string root)
    {
        foreach (var version in tab.Versions.OrderByDescending(v => v.Number).Skip(MaxVersions).ToList()) Remove(tab, version, root);
    }

    private static void Remove(StoredTab tab, StoredTabVersion version, string root)
    {
        tab.Versions.Remove(version);
        try
        {
            if (Within(root, version.File) is { } path && File.Exists(path)) File.Delete(path);
        }
        catch (IOException) { /* A locked copy stays on disk; the project does not list it any more. */ }
        catch (UnauthorizedAccessException) { /* Same. */ }
    }

    /// <summary>The full path of a stored file, or null when it would point outside the tab folder.</summary>
    private static string? Within(string root, string relative)
    {
        var full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    private static bool IsEmbeddedAudio(ZipArchiveEntry entry) =>
        entry.FullName.Contains("Assets/", StringComparison.OrdinalIgnoreCase) &&
        AudioExtensions.Contains(Path.GetExtension(entry.Name).ToLowerInvariant());

    private static long? StrippedSize(string source)
    {
        try
        {
            using var zip = ZipFile.OpenRead(source);
            var audio = zip.Entries.Where(IsEmbeddedAudio).ToList();
            return audio.Count == 0 ? null : new FileInfo(source).Length - audio.Sum(e => e.CompressedLength);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static void WriteWithoutAudio(string source, string target)
    {
        using var input = ZipFile.OpenRead(source);
        using var output = ZipFile.Open(target, ZipArchiveMode.Create);
        foreach (var entry in input.Entries.Where(e => !IsEmbeddedAudio(e)))
        {
            var copy = output.CreateEntry(entry.FullName, CompressionLevel.Optimal);
            copy.LastWriteTime = entry.LastWriteTime;
            using var from = entry.Open();
            using var to = copy.Open();
            from.CopyTo(to);
        }
    }
}
