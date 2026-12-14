namespace DotCharter.Services.Audio.StemSeparation;

/// <summary>
///     The file work around re-separating a song whose stem folder already holds
///     WAVs. Stems the user keeps are MOVED into <c>.backup</c> so the separator
///     cannot clobber them; after a cancel or a failure they go back as they were,
///     and after a successful run they go back only where the model produced
///     nothing under the same name. A staging failure restores earlier moves and aborts the
///     replacement. Recovery failures log where the last copy can still be found.
/// </summary>
public sealed class StemFolderBackup
{
    private readonly string _outputDir;
    private readonly string _backupDir;
    private readonly IAppLogger _logger;
    private string? _replacedDir;
    private readonly Dictionary<string, string> _backedUp = new(StringComparer.OrdinalIgnoreCase);

    private StemFolderBackup(string outputDir, IReadOnlyDictionary<string, string> existing, IAppLogger logger)
    {
        _outputDir = outputDir;
        _backupDir = Path.Combine(outputDir, ".backup");
        _logger = logger;
        Existing = existing;
    }

    /// <summary>The WAVs already in the folder, by stem name.</summary>
    public IReadOnlyDictionary<string, string> Existing { get; }

    /// <summary>The stems moved aside, by name, to the path they wait at.</summary>
    public IReadOnlyDictionary<string, string> BackedUp => _backedUp;

    public static StemFolderBackup Open(string outputDir, IAppLogger logger)
    {
        var existing = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(outputDir))
        {
            foreach (var file in Directory.EnumerateFiles(outputDir, "*.wav", SearchOption.TopDirectoryOnly))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                existing[name] = file;
            }
        }

        return new StemFolderBackup(outputDir, existing, logger);
    }

    /// <summary>Stage "keep" stems to a sibling folder so the separator can't clobber them.</summary>
    public void MoveAside(IReadOnlyCollection<string> names)
    {
        if (names.Count == 0)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(_backupDir);
            foreach (var name in names)
            {
                if (!Existing.TryGetValue(name, out var src))
                {
                    continue;
                }

                var dst = Path.Combine(_backupDir, Path.GetFileName(src));
                try
                {
                    // Delete-then-Move is two steps with a window between
                    // them: a failure after the Delete has destroyed the
                    // destination for nothing. File.Move(overwrite) is one.
                    File.Move(src, dst, overwrite: true);
                    _backedUp[name] = dst;
                }
                catch (Exception ex)
                {
                    _logger.Warning(AppLogCategory.Audio, $"Could not back up stem '{name}'", ex);
                    throw;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(AppLogCategory.Audio, "Stem backup pre-staging failed", ex);
            Restore();
            throw;
        }
    }

    /// <summary>
    ///     Puts the "keep" stems back after a cancel or a failed separation.
    ///     <para>
    ///         This is the LAST copy of those files — they were MOVED into
    ///         <c>.backup</c> so the separator could not clobber them — so a failure
    ///         here is the user's stems gone. It must not be a
    ///         <c>catch { Debug.WriteLine }</c>, which a Release build strips
    ///         entirely, and a Delete-then-Move whose two steps left a window where
    ///         a failure had already destroyed the destination for nothing.
    ///     </para>
    /// </summary>
    public void Restore()
    {
        foreach (var backupPath in _backedUp.Values)
        {
            try
            {
                var restored = Path.Combine(_outputDir, Path.GetFileName(backupPath));
                File.Move(backupPath, restored, overwrite: true);
            }
            catch (Exception ex)
            {
                _logger.Warning(AppLogCategory.Audio,
                    $"Could not restore the backed-up stem '{Path.GetFileName(backupPath)}'; it is still " +
                    $"in '{Path.GetDirectoryName(backupPath)}': {ex.Message}");
            }
        }

        DeleteEmptyBackupDir();
    }

    /// <summary>
    ///     Post-flight: every stem moved aside goes back into place UNLESS the model
    ///     produced one under the same name. A stem the model makes is never kept from an
    ///     older set (a 6-stem run kept guitar and piano made from other audio), so
    ///     the fresh one stays and the old copy is dropped. Returns the stem set the project
    ///     should register.
    /// </summary>
    public List<StemTrack> ApplyKept(IReadOnlyList<StemTrack> produced)
    {
        var producedNames = new HashSet<string>(produced.Select(s => s.Name), StringComparer.OrdinalIgnoreCase);
        var finalStems = new List<StemTrack>(produced);
        foreach (var (name, backupPath) in _backedUp)
        {
            if (producedNames.Contains(name))
            {
                DropSupersededBackup(name, backupPath);
                continue;
            }

            var restored = Path.Combine(_outputDir, Path.GetFileName(backupPath));
            try
            {
                File.Move(backupPath, restored, overwrite: true);
                finalStems.Add(new StemTrack { Name = name, Path = restored });
            }
            catch (Exception ex)
            {
                _logger.Warning(AppLogCategory.Audio, $"Could not restore kept stem '{name}'", ex);
            }
        }

        DeleteEmptyBackupDir();
        return finalStems;
    }

    /// <summary>
    ///     After a successful run: a folder stem made from other audio that the
    ///     model did not remake is MOVED into <c>replaced-&lt;timestamp&gt;</c> beside the stems,
    ///     never deleted, and its name returned so the project stops listing it. One the
    ///     model remade was already overwritten. A stem that cannot be moved stays where
    ///     it is and is returned as failed so the caller can mute and warn.
    /// </summary>
    public StaleStemMove MoveStaleAside(IReadOnlyList<StemLengthMismatch> stale, IReadOnlyList<StemTrack> produced)
    {
        var moved = new List<string>();
        var failed = new List<string>();
        foreach (var m in stale)
        {
            if (produced.Any(p => string.Equals(p.Name, m.Name, StringComparison.OrdinalIgnoreCase))) continue;
            try
            {
                var folder = _replacedDir ??= CreateReplacedDir();
                var target = Path.Combine(folder, Path.GetFileName(m.Path));
                File.Move(m.Path, target);
                moved.Add(m.Name);
                _logger.Info(AppLogCategory.Audio,
                    $"Moved the stem '{m.Name}' to '{folder}': it was made from other audio. Nothing was deleted.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add(m.Name);
                _logger.Warning(AppLogCategory.Audio,
                    $"Could not move the mismatched stem '{m.Path}' aside; it stays where it is", ex);
            }
        }

        return new StaleStemMove(moved, failed, _replacedDir);
    }

    private string CreateReplacedDir()
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var dir = Path.Combine(_outputDir, "replaced-" + stamp);
        for (var i = 2; Directory.Exists(dir); i++) dir = Path.Combine(_outputDir, $"replaced-{stamp}-{i}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private void DropSupersededBackup(string name, string backupPath)
    {
        _logger.Info(AppLogCategory.Audio,
            $"The model produced '{name}' itself; using the new stem instead of the older one that was set aside.");
        try
        {
            var folder = _replacedDir ??= CreateReplacedDir();
            File.Move(backupPath, Path.Combine(folder, Path.GetFileName(backupPath)));
            _logger.Info(AppLogCategory.Audio, $"The older '{name}' stem was moved to '{folder}'. Nothing was deleted.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Warning(AppLogCategory.Audio,
                $"Could not move the older '{name}' stem aside; it is still in '{_backupDir}'", ex);
        }
    }

    private void DeleteEmptyBackupDir()
    {
        try
        {
            if (Directory.Exists(_backupDir) && !Directory.EnumerateFileSystemEntries(_backupDir).Any())
            {
                Directory.Delete(_backupDir);
            }
        }
        catch (Exception ex)
        {
            _logger.Debug(AppLogCategory.Audio, $"Empty stem backup dir not deletable ({_backupDir}): {ex.Message}");
        }
    }
}

/// <summary>Where mismatched stems went: moved (with the folder), or failed to move and left in place.</summary>
public sealed record StaleStemMove(IReadOnlyList<string> Moved, IReadOnlyList<string> Failed, string? Folder);
