using System.Text;

namespace DotCharter.Tone.Audio.Tonelab;

/// <summary>A file's identity on disk: the volume serial and the file index (what <c>GetFileInformationByHandle</c> reports). Two names with one identity are hardlinks of one file.</summary>
public readonly record struct GameFileId(uint VolumeSerial, ulong FileIndex);

/// <summary>A file's size and last write time: when both are unchanged, a hash taken earlier still holds.</summary>
public readonly record struct GameFileStamp(long Length, DateTime LastWriteUtc);

/// <summary><c>CreateHardLinkW</c> failed with <c>ERROR_NOT_SAME_DEVICE</c>: the mirror and the game are on different volumes.</summary>
public sealed class GameMirrorCrossVolumeException(string message) : IOException(message);

/// <summary>
///     The file operations the mirror needs, so its upkeep runs over memory in tests and over Win32
///     in the app (<see cref="Win32GameMirrorFileSystem" />). No member opens an existing file for
///     writing: a mirror name may be a hardlink, and writing through it writes the game's original.
/// </summary>
public interface IGameMirrorFileSystem
{
    bool FileExists(string path);

    /// <summary>True for a real folder or a junction.</summary>
    bool DirectoryExists(string path);

    /// <summary>The target of the junction at <paramref name="path" />, or null when it is none.</summary>
    string? JunctionTarget(string path);

    /// <summary>The identity of the file at <paramref name="path" />, or null when there is none. Opens it with no read or write access.</summary>
    GameFileId? FileId(string path);

    /// <summary>The size and last write time of the file at <paramref name="path" />, or null when there is none.</summary>
    GameFileStamp? Stamp(string path);

    /// <summary>The SHA-256 of the file's bytes as lowercase hex. Opens it for reading only.</summary>
    string Sha256(string path);

    /// <summary>The names (not paths) of the files directly in <paramref name="directory" /> matching <paramref name="pattern" />.</summary>
    IReadOnlyList<string> FileNames(string directory, string pattern);

    void CreateDirectory(string path);

    /// <summary>Adds the name <paramref name="link" /> to <paramref name="existing" />; throws <see cref="GameMirrorCrossVolumeException" /> across volumes.</summary>
    void CreateHardLink(string link, string existing);

    void CreateJunction(string link, string target);

    /// <summary>Removes the junction itself (<c>RemoveDirectory</c>), never recursively: its target's contents are untouched.</summary>
    void RemoveJunction(string path);

    /// <summary>Removes a NAME; a linked original keeps its data.</summary>
    void DeleteFile(string path);

    /// <summary>Copies into a NEW file; the destination must not exist.</summary>
    void CopyToNewFile(string source, string destination);

    /// <summary>Writes a NEW file; the destination must not exist.</summary>
    void WriteNewFile(string path, byte[] bytes);
}

/// <summary>What one <see cref="TonelabGameMirror.Prepare" /> did.</summary>
public enum GameMirrorOutcome
{
    /// <summary>The mirror is up to date at <see cref="GameMirrorResult.Root" />.</summary>
    Ready,

    /// <summary>No mirror is possible (the game is on another volume and the game's volume is not writable): the live folder is the fallback.</summary>
    CrossVolume,

    /// <summary>The game folder is unknown or holds no <c>Rocksmith2014.exe</c>.</summary>
    NoGame,

    /// <summary>A file operation failed, or the mirror holds a real folder where a junction belongs; nothing recursive is ever deleted.</summary>
    Failed
}

/// <summary>What one upkeep did; <paramref name="CacheNote" /> says which file the mirror's <c>cache.psarc</c> links and why.</summary>
public sealed record GameMirrorResult(GameMirrorOutcome Outcome, string? Root, string Detail, string CacheNote = "");

/// <summary>
///     The tone-server folder (tonelab's HANDOVER, "The tone-server folder"): a mirror of the game
///     folder without copies, so the live game folder is never changed. The upkeep runs at every
///     start, while the game is closed: the read-only game files are hardlinks, checked by identity
///     and relinked when stale (a game update writes new files); new root <c>*.psarc</c> are linked
///     and vanished ones dropped; <c>base</c>, <c>guitarcade</c>, <c>venues</c>, <c>UPlay</c> are
///     junctions; <c>Rocksmith.ini</c> is copied fresh (the user's settings); <c>RS_ASIO.ini</c> is the
///     mirror's own, driverless; <c>Tmp</c> exists. rs7string, RSMods, the CDLC enabler and <c>dlc</c>
///     stay out. Real files are only ever created NEW (the old name deleted first), so nothing
///     writes through a hardlink. Pure over <see cref="IGameMirrorFileSystem" />.
/// </summary>
public sealed class TonelabGameMirror
{
    public const string ExeName = "Rocksmith2014.exe";
    public const string SettingsIniName = "Rocksmith.ini";
    public const string TmpFolderName = "Tmp";
    public const string GameVolumeFolderName = "tonelab-game";

    /// <summary>The read-only game files the mirror links (plus every root <c>*.psarc</c>).</summary>
    public static IReadOnlyList<string> LinkedFiles { get; } =
        [ExeName, "steam_api.dll", "bink2w32.dll", "systemdetection.dll", "uplay_r1_loader.dll", "metadata", "avrt.dll", "RS_ASIO.dll"];

    public static IReadOnlyList<string> Junctions { get; } = ["base", "guitarcade", "venues", "UPlay"];

    /// <summary>Kept out on purpose: rs7string, RSMods, the CDLC enabler (the system DLLs load instead) and the DLC folder.</summary>
    public static IReadOnlyList<string> LeftOut { get; } = ["dinput8.dll", "xinput1_3.dll", "D3DX9_42.dll", "dlc"];

    /// <summary>The mirror's own RS_ASIO.ini: no ASIO driver, no WASAPI pass-through, so the game opens no audio device.</summary>
    public static readonly byte[] DriverlessIni = Encoding.ASCII.GetBytes(
        "; tonelab mirror (DotCharter): driverless (no ASIO driver, no WASAPI pass-through)\r\n" +
        "[Config]\r\nEnableWasapiOutputs=0\r\nEnableWasapiInputs=0\r\nEnableAsio=0\r\n\r\n" +
        "[Asio.Output]\r\nDriver=\r\n\r\n[Asio.Input.0]\r\nDriver=\r\n\r\n[Asio.Input.1]\r\nDriver=\r\n\r\n[Asio.Input.Mic]\r\nDriver=\r\n");

    public const string CacheName = "cache.psarc";

    /// <summary>
    ///     Known Fast Load copies of <c>cache.psarc</c> by SHA-256 (tonelab's mirror script). The stock file
    ///     plays the full intro before the title screen, about 23 s more at a fixed frame rate even with
    ///     the window hidden; a Fast Load copy skips it. The mirror cannot build one itself, so it links a
    ///     copy the user already has in the game folder.
    /// </summary>
    public static IReadOnlyDictionary<string, string> FastCaches { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["74f522895605936266ead50c55cb7a0918d316bfec62805e0d94c08489750f0c"] = "RSMods Fast Load (2026-10-11 copy)"
    };

    private const string PsarcPattern = "*.psarc";
    private const string BakPattern = "*.bak";

    private readonly IGameMirrorFileSystem _files;
    private readonly string _primaryRoot;
    private readonly IReadOnlyDictionary<string, string> _fastCaches;

    // Hashes by path, valid while the file's size and write time stay the same, so a rebuild does not read a 100 MB file again.
    private readonly Dictionary<string, (GameFileStamp Stamp, string Hash)> _hashes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A mirror that knows the shipped Fast Load copies (<see cref="FastCaches" />).</summary>
    public TonelabGameMirror(IGameMirrorFileSystem files, string primaryRoot)
        : this(files, primaryRoot, FastCaches)
    {
    }

    /// <summary>A mirror with its own table of known Fast Load hashes (tests).</summary>
    public TonelabGameMirror(IGameMirrorFileSystem files, string primaryRoot, IReadOnlyDictionary<string, string> fastCaches)
    {
        _files = files;
        _primaryRoot = primaryRoot;
        _fastCaches = fastCaches;
    }

    /// <summary>tonelab's own default: <c>%LOCALAPPDATA%\tonelab\game</c>, through DotCharter's data root.</summary>
    public static string DefaultRoot => Path.Combine(UserDataFolders.LocalAppData, "tonelab", "game");

    /// <summary>The mirror on the game's own volume (<c>&lt;drive&gt;:\tonelab-game</c>), for a game on another volume than the primary root.</summary>
    public static string GameVolumeRoot(string gameDirectory) =>
        Path.Combine(Path.GetPathRoot(Path.GetFullPath(gameDirectory)) ?? "", GameVolumeFolderName);

    /// <summary>
    ///     Whether <paramref name="exePath" /> is the game's exe inside one of the mirrors DotCharter starts it from:
    ///     <see cref="DefaultRoot" /> or the one on the game's volume. Such a game is one DotCharter started earlier.
    /// </summary>
    public static bool IsMirrorExe(string? exePath, string? gameDirectory)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !string.Equals(Path.GetFileName(exePath), ExeName, StringComparison.OrdinalIgnoreCase)) return false;
        var folder = Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(Path.GetFullPath(exePath)) ?? "");
        return SameFolder(folder, DefaultRoot) || (!string.IsNullOrWhiteSpace(gameDirectory) && SameFolder(folder, GameVolumeRoot(gameDirectory)));
    }

    private static bool SameFolder(string a, string b) =>
        string.Equals(a, Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    ///     Brings the mirror up to date: at the primary root, else (hardlinks across volumes) on the
    ///     game's volume, else <see cref="GameMirrorOutcome.CrossVolume" />. Call only while the game is closed.
    /// </summary>
    public GameMirrorResult Prepare(string? gameDirectory)
    {
        if (string.IsNullOrWhiteSpace(gameDirectory) || !_files.FileExists(Path.Combine(gameDirectory, ExeName)))
        {
            return new GameMirrorResult(GameMirrorOutcome.NoGame, null, "no Rocksmith2014.exe in the game folder");
        }

        var crossVolume = "";
        foreach (var root in new[] { _primaryRoot, GameVolumeRoot(gameDirectory) }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                return Upkeep(root, gameDirectory);
            }
            catch (GameMirrorCrossVolumeException ex)
            {
                crossVolume = ex.Message;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && root != _primaryRoot && !_files.DirectoryExists(root))
            {
                // The game's volume is not writable here: no mirror at all.
                crossVolume = ex.Message;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new GameMirrorResult(GameMirrorOutcome.Failed, root, ex.Message);
            }
        }

        return new GameMirrorResult(GameMirrorOutcome.CrossVolume, null, crossVolume);
    }

    private GameMirrorResult Upkeep(string root, string game)
    {
        _files.CreateDirectory(root);
        var gamePsarcs = _files.FileNames(game, PsarcPattern);
        var cacheNote = "";
        // The exe first: across volumes the first link fails before anything else is written.
        foreach (var name in LinkedFiles.Concat(gamePsarcs))
        {
            var source = Path.Combine(game, name);
            if (string.Equals(name, CacheName, StringComparison.OrdinalIgnoreCase)) (source, cacheNote) = CacheSource(game);
            LinkFile(source, Path.Combine(root, name));
        }

        var keep = new HashSet<string>(gamePsarcs, StringComparer.OrdinalIgnoreCase);
        foreach (var stale in _files.FileNames(root, PsarcPattern).Where(n => !keep.Contains(n))) _files.DeleteFile(Path.Combine(root, stale));

        foreach (var name in Junctions)
        {
            if (Junction(root, game, name) is { } fault) return new GameMirrorResult(GameMirrorOutcome.Failed, root, fault);
        }

        foreach (var name in LeftOut)
        {
            if (RemoveLeftOut(Path.Combine(root, name)) is { } fault) return new GameMirrorResult(GameMirrorOutcome.Failed, root, fault);
        }

        var settings = Path.Combine(root, SettingsIniName);
        RemoveFile(settings);
        if (_files.FileExists(Path.Combine(game, SettingsIniName))) _files.CopyToNewFile(Path.Combine(game, SettingsIniName), settings);
        var rsAsio = Path.Combine(root, RsAsioIniGuard.IniName);
        RemoveFile(rsAsio);
        _files.WriteNewFile(rsAsio, DriverlessIni);
        _files.CreateDirectory(Path.Combine(root, TmpFolderName));
        return new GameMirrorResult(GameMirrorOutcome.Ready, root, "", cacheNote);
    }

    /// <summary>
    ///     The file the mirror's <c>cache.psarc</c> links to: the game's own one when it is a known Fast Load
    ///     copy, else a known copy beside it (<c>cache*.psarc</c>, then <c>cache*.bak</c>), else the game's
    ///     own one with the reason the boot is slower. Only reads the game folder.
    /// </summary>
    private (string Source, string Note) CacheSource(string game)
    {
        var own = Path.Combine(game, CacheName);
        if (FastCacheLabel(own) is { } label) return (own, label);
        var candidates = Sorted(_files.FileNames(game, PsarcPattern)).Concat(Sorted(_files.FileNames(game, BakPattern)))
            .Where(n => n.StartsWith("cache", StringComparison.OrdinalIgnoreCase) && !string.Equals(n, CacheName, StringComparison.OrdinalIgnoreCase));
        foreach (var name in candidates)
        {
            var path = Path.Combine(game, name);
            if (FastCacheLabel(path) is { } found) return (path, $"{found} from {name}");
        }

        return (own, "no Fast Load copy found: the boot plays the full intro (about 23 s slower)");
    }

    private static IEnumerable<string> Sorted(IEnumerable<string> names) => names.Order(StringComparer.OrdinalIgnoreCase);

    private string? FastCacheLabel(string path)
    {
        if (_files.Stamp(path) is not { } stamp) return null;
        if (!_hashes.TryGetValue(path, out var known) || known.Stamp != stamp)
        {
            known = (stamp, _files.Sha256(path));
            _hashes[path] = known;
        }

        return _fastCaches.GetValueOrDefault(known.Hash);
    }

    /// <summary>A missing or stale name is dropped and linked again; a file the game lacks leaves the mirror too.</summary>
    private void LinkFile(string source, string link)
    {
        if (_files.FileId(source) is not { } original)
        {
            RemoveFile(link);
            return;
        }

        if (_files.FileId(link) == original) return;
        RemoveFile(link);
        _files.CreateHardLink(link, source);
    }

    /// <summary>Null when the junction is in place; otherwise the reason it cannot be.</summary>
    private string? Junction(string root, string game, string name)
    {
        var link = Path.Combine(root, name);
        var target = Path.Combine(game, name);
        var current = _files.JunctionTarget(link);
        if (current is not null && SamePath(current, target) && _files.DirectoryExists(target)) return null;
        if (current is not null) _files.RemoveJunction(link);
        else if (_files.DirectoryExists(link)) return $"{link} is a real folder, not a junction; it is left alone";
        if (_files.DirectoryExists(target)) _files.CreateJunction(link, target);
        return null;
    }

    private string? RemoveLeftOut(string path)
    {
        if (_files.JunctionTarget(path) is not null) _files.RemoveJunction(path);
        else if (_files.DirectoryExists(path)) return $"{path} is a real folder; the mirror must not carry it";
        else RemoveFile(path);
        return null;
    }

    private void RemoveFile(string path)
    {
        if (_files.FileExists(path)) _files.DeleteFile(path);
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
            StringComparison.OrdinalIgnoreCase);
}
