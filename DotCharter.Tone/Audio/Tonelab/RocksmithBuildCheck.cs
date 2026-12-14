using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DotCharter.Tone.Audio.Tonelab;

/// <summary>Which Rocksmith 2014 exe this is, as far as tonelab cares.</summary>
public enum RocksmithBuild
{
    /// <summary>The September 2022 build; tonelab supports it.</summary>
    September2022,

    /// <summary>The Learn &amp; Play build; tonelab supports it too.</summary>
    LearnAndPlay,

    /// <summary>Any other exe, or one whose header could not be read; tonelab cannot patch it.</summary>
    Unknown
}

/// <summary>
///     Tells the Rocksmith builds apart by the PE header's <c>OptionalHeader.CheckSum</c>. It only
///     looks at the first bytes of the file, so it never has to read the whole exe.
/// </summary>
public static class RocksmithBuildClassifier
{
    /// <summary>The checksum of the September 2022 <c>Rocksmith2014.exe</c>.</summary>
    public const uint September2022CheckSum = 0x00B13D7C;

    /// <summary>The checksum of the Learn &amp; Play <c>Rocksmith2014.exe</c>.</summary>
    public const uint LearnAndPlayCheckSum = 0x0176EC34;

    /// <summary>How many bytes from the start of the exe the check reads. The PE header of any normal exe sits well inside this.</summary>
    public const int HeaderBytes = 4096;

    // e_lfanew in the DOS header; after "PE\0\0" come the 20-byte COFF header and the optional header,
    // whose CheckSum sits at offset 64 in both the 32-bit and the 64-bit layout.
    private const int PeOffsetField = 0x3C;
    private const int CheckSumInOptionalHeader = 4 + 20 + 64;

    /// <summary>The checksum in <paramref name="head" />, or null when it is not a PE file or is cut short.</summary>
    public static uint? ReadCheckSum(ReadOnlySpan<byte> head)
    {
        if (head.Length < PeOffsetField + 4 || head[0] != 'M' || head[1] != 'Z') return null;
        var pe = BinaryPrimitives.ReadInt32LittleEndian(head[PeOffsetField..]);
        if (pe < 0 || pe > head.Length - CheckSumInOptionalHeader - 4) return null;
        if (head[pe] != 'P' || head[pe + 1] != 'E' || head[pe + 2] != 0 || head[pe + 3] != 0) return null;
        return BinaryPrimitives.ReadUInt32LittleEndian(head[(pe + CheckSumInOptionalHeader)..]);
    }

    public static RocksmithBuild FromCheckSum(uint? checkSum) => checkSum switch
    {
        September2022CheckSum => RocksmithBuild.September2022,
        LearnAndPlayCheckSum => RocksmithBuild.LearnAndPlay,
        _ => RocksmithBuild.Unknown
    };

    public static RocksmithBuild Classify(ReadOnlySpan<byte> head) => FromCheckSum(ReadCheckSum(head));
}

/// <summary>Reads the first bytes of an exe; the build check's only contact with the disk.</summary>
public interface IExeHeaderReader
{
    /// <summary>Up to <paramref name="count" /> bytes from the start of <paramref name="path" />, or null when the file cannot be read.</summary>
    byte[]? ReadHead(string path, int count);
}

/// <summary>Reads the head of a file on disk, read-only and shared, so a running game or a hardlink is never disturbed.</summary>
public sealed class FileExeHeaderReader : IExeHeaderReader
{
    public static FileExeHeaderReader Instance { get; } = new();

    public byte[]? ReadHead(string path, int count)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[count];
            var read = file.ReadAtLeast(buffer, count, throwOnEndOfStream: false);
            return buffer[..read];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}

/// <summary>What the check found: the build, the checksum it read (null when none), and the exe it looked at (null when none was found).</summary>
public sealed record RocksmithBuildCheck(RocksmithBuild Build, uint? CheckSum, string? ExePath)
{
    public static RocksmithBuildCheck NoExe { get; } = new(RocksmithBuild.Unknown, null, null);

    public bool IsSupported => Build is RocksmithBuild.September2022 or RocksmithBuild.LearnAndPlay;

    public override string ToString() => ExePath is null
        ? "no Rocksmith2014.exe found"
        : $"{Build} (checksum {(CheckSum is { } sum ? "0x" + sum.ToString("X8", System.Globalization.CultureInfo.InvariantCulture) : "unreadable")}) in {ExePath}";
}

/// <summary>Finds the exe the launcher is about to start or attach to and checks its build.</summary>
public interface IRocksmithBuildProbe
{
    /// <summary>The game folder's <c>Rocksmith2014.exe</c>, the one a start runs (the mirror hardlinks it); <see cref="RocksmithBuildCheck.NoExe" /> when no game folder is known.</summary>
    RocksmithBuildCheck ForGameFolder();

    /// <summary>The image of the running process <paramref name="processId" />; unknown when its path cannot be read.</summary>
    RocksmithBuildCheck ForProcess(int processId);
}

/// <summary>The build probe over a header reader, the game folder lookup and a pid-to-image lookup.</summary>
public sealed class RocksmithBuildProbe(IExeHeaderReader reader, Func<string?> gameDirectory, Func<int, string?> processImage) : IRocksmithBuildProbe
{
    public RocksmithBuildCheck ForGameFolder() =>
        gameDirectory() is { Length: > 0 } folder ? Check(Path.Combine(folder, TonelabGameMirror.ExeName)) : RocksmithBuildCheck.NoExe;

    public RocksmithBuildCheck ForProcess(int processId) =>
        processImage(processId) is { Length: > 0 } image ? Check(image) : new RocksmithBuildCheck(RocksmithBuild.Unknown, null, $"pid {processId}");

    private RocksmithBuildCheck Check(string exe)
    {
        var sum = reader.ReadHead(exe, RocksmithBuildClassifier.HeaderBytes) is { } head ? RocksmithBuildClassifier.ReadCheckSum(head) : null;
        return new RocksmithBuildCheck(RocksmithBuildClassifier.FromCheckSum(sum), sum, exe);
    }
}

/// <summary>The full image path of a running process, through <c>QueryFullProcessImageNameW</c> (works from a 64-bit app on the 32-bit game).</summary>
public static partial class ProcessImagePath
{
    private const uint QueryLimitedInformation = 0x1000;

    public static string? Of(int processId)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var handle = OpenProcess(QueryLimitedInformation, false, (uint)processId);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var buffer = new char[32768];
            var length = (uint)buffer.Length;
            return QueryFullProcessImageNameW(handle, 0, buffer, ref length) ? new string(buffer, 0, (int)length) : null;
        }
        catch (Win32Exception)
        {
            return null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageNameW(IntPtr process, uint flags, [Out] char[] name, ref uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);
}
