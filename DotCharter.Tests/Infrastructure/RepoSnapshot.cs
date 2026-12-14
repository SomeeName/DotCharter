using System.Collections.Concurrent;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     One lazy, thread-safe picture of the repo that every lint class shares (#1701): the
///     tracked file list (<c>git ls-files</c> once), each file's bytes and text read once, and
///     each C# file parsed once. Lint classes run in parallel, so every cache is a
///     <see cref="Lazy{T}" /> or a <see cref="ConcurrentDictionary{TKey,TValue}" />. Nothing is
///     read until a lint asks for it. Paths are repo-relative with forward slashes.
/// </summary>
internal static class RepoSnapshot
{
    private static readonly Lazy<string[]> TrackedList = new(static () => RepoFileList.Tracked(TestPaths.RepoRoot()));
    private static readonly Lazy<string[]> SourceList = new(EnumerateProductSources);
    private static readonly ConcurrentDictionary<string, Lazy<byte[]?>> BytesCache = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, Lazy<string?>> TextCache = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, Lazy<string?>> RawTextCache = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, Lazy<SyntaxTree?>> TreeCache = new(StringComparer.Ordinal);

    private static readonly CSharpParseOptions PreviewOptions = new(LanguageVersion.Preview);

    /// <summary>The repo root.</summary>
    public static string Root => TestPaths.RepoRoot();

    /// <summary>True when the root is a git checkout (a <c>.git</c> folder or file).</summary>
    public static bool IsGitCheckout => Path.Exists(Path.Combine(Root, ".git"));

    /// <summary>The tracked files (<c>git ls-files</c>, run once). When git is not installed:
    /// every file under the root except <c>.git</c>, <c>bin</c> and <c>obj</c>.</summary>
    public static IReadOnlyList<string> TrackedFiles => TrackedList.Value;

    /// <summary>Every <c>*.cs</c> under a <c>DotCharter.*</c> project folder (tracked or not, as the
    /// per-lint enumerations were), without <c>bin</c> and <c>obj</c>; includes the test project.</summary>
    public static IReadOnlyList<string> ProductSources => SourceList.Value;

    /// <summary>The file's bytes, or null when it does not exist (a submodule gitlink, a file deleted in the work tree).
    /// The array is shared: do not change it.</summary>
    public static byte[]? Bytes(string relative) =>
        BytesCache.GetOrAdd(relative, static r => new Lazy<byte[]?>(() => ReadBytes(r))).Value;

    /// <summary>The file as UTF-8 text, or null when it is missing or binary (a NUL in its first 8 KiB).</summary>
    public static string? Text(string relative) =>
        TextCache.GetOrAdd(relative, static r => new Lazy<string?>(() => ReadText(r))).Value;

    /// <summary>The file decoded like <see cref="File.ReadAllText(string, Encoding)" /> (UTF-8, a BOM is dropped),
    /// binary or not; null when it does not exist. Read once, shared by every lint.</summary>
    public static string? RawText(string relative) =>
        RawTextCache.GetOrAdd(relative, static r => new Lazy<string?>(() =>
        {
            var bytes = Bytes(r);
            if (bytes is null) return null;

            using var reader = new StreamReader(new MemoryStream(bytes, writable: false), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        })).Value;

    /// <summary>The file parsed once with the preview language version; null when it does not exist.</summary>
    public static SyntaxTree? Tree(string relative) =>
        TreeCache.GetOrAdd(relative, static r => new Lazy<SyntaxTree?>(() =>
            Text(r) is { } text ? CSharpSyntaxTree.ParseText(text, PreviewOptions) : null)).Value;

    private static readonly ConcurrentDictionary<string, Lazy<string[]>> Listings = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Same files as <see cref="Directory.EnumerateFiles(string, string, SearchOption)" />, listed once per folder
    /// and pattern and shared by every lint (#1701). Folders outside the repo root are listed fresh.</summary>
    public static IEnumerable<string> EnumerateFiles(string dir, string pattern, SearchOption option) =>
        Listing(dir, pattern, option.ToString(), () => Directory.EnumerateFiles(dir, pattern, option));

    public static IEnumerable<string> EnumerateFiles(string dir, string pattern) =>
        EnumerateFiles(dir, pattern, SearchOption.TopDirectoryOnly);

    public static IEnumerable<string> EnumerateFiles(string dir) => EnumerateFiles(dir, "*");

    public static IEnumerable<string> EnumerateFiles(string dir, string pattern, EnumerationOptions options) =>
        Listing(
            dir,
            pattern,
            $"{options.RecurseSubdirectories}|{options.MatchType}|{options.MatchCasing}|{options.AttributesToSkip}|{options.IgnoreInaccessible}|{options.MaxRecursionDepth}|{options.ReturnSpecialDirectories}",
            () => Directory.EnumerateFiles(dir, pattern, options));

    public static string[] GetFiles(string dir, string pattern, SearchOption option) => [.. EnumerateFiles(dir, pattern, option)];

    public static string[] GetFiles(string dir, string pattern) => [.. EnumerateFiles(dir, pattern)];

    public static string[] GetFiles(string dir) => [.. EnumerateFiles(dir)];

    /// <summary>Same text as <see cref="File.ReadAllText(string)" />, read once for a file under the repo root.</summary>
    public static string ReadAllText(string path)
    {
        if (!UnderRepoRoot(path)) return File.ReadAllText(path);
        var relative = Path.GetRelativePath(Root, Path.GetFullPath(path)).Replace('\\', '/');
        return RawText(relative) ?? File.ReadAllText(path);
    }

    internal static IEnumerable<string> Listing(string dir, string pattern, string signature, Func<IEnumerable<string>> walk)
    {
        if (!UnderRepoRoot(dir)) return walk();
        var key = $"{Path.GetFullPath(dir)}|{pattern}|{signature}";
        return Listings.GetOrAdd(key, _ => new Lazy<string[]>(() => [.. walk()])).Value;
    }

    internal static bool UnderRepoRoot(string path)
    {
        var root = Path.GetFullPath(Root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when the bytes look binary (a NUL in the first 8 KiB).</summary>
    public static bool IsBinary(byte[] bytes) => bytes.AsSpan(0, Math.Min(bytes.Length, 8192)).Contains((byte)0);

    private static byte[]? ReadBytes(string relative)
    {
        var path = Path.Combine(Root, relative);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    private static string? ReadText(string relative)
    {
        var bytes = Bytes(relative);
        return bytes is null || IsBinary(bytes) ? null : Encoding.UTF8.GetString(bytes);
    }

    private static string[] EnumerateProductSources()
    {
        var root = Root;
        var result = new List<string>();
        foreach (var project in Directory.EnumerateDirectories(root, "DotCharter.*"))
        {
            foreach (var file in Directory.EnumerateFiles(project, "*.cs", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (relative.Contains("/bin/", StringComparison.Ordinal) || relative.Contains("/obj/", StringComparison.Ordinal))
                    continue;

                result.Add(relative);
            }
        }

        result.Sort(StringComparer.Ordinal);
        return [.. result];
    }
}
