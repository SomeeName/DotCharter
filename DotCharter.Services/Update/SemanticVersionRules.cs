namespace DotCharter.Services.Update;

/// <summary>Pure SemVer validation and precedence, independent of assembly version numbers.</summary>
/// <remarks>
///     Parsed by hand in one pass, not with a regex. Every project load runs a file's
///     writer stamp through <see cref="ParseTag" />, and the regex it replaced had a
///     one-second match timeout: on a busy machine, or with a long stamp, the load
///     threw. A single pass needs no timeout at all.
/// </remarks>
internal static class SemanticVersionRules
{
    internal static string? ParseTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var text = tag.Trim();
        if (text.StartsWith('v') || text.StartsWith('V')) text = text[1..];
        return IsValid(text) ? text.Split('+')[0] : null;
    }

    // MAJOR.MINOR.PATCH, then an optional -prerelease, then an optional +build.
    private static bool IsValid(string text)
    {
        var span = text.AsSpan();
        var plus = span.IndexOf('+');
        if (plus >= 0 && !AreIdentifiers(span[(plus + 1)..], checkLeadingZeros: false)) return false;
        var version = plus >= 0 ? span[..plus] : span;
        var dash = version.IndexOf('-');
        if (dash >= 0 && !AreIdentifiers(version[(dash + 1)..], checkLeadingZeros: true)) return false;
        var core = dash >= 0 ? version[..dash] : version;
        var parts = 0;
        foreach (var range in core.Split('.'))
        {
            if (++parts > 3 || !IsCoreNumber(core[range])) return false;
        }
        return parts == 3;
    }

    private static bool IsCoreNumber(ReadOnlySpan<char> part) =>
        part.Length > 0 && !part.ContainsAnyExceptInRange('0', '9') && (part.Length == 1 || part[0] != '0');

    // Dot-separated, non-empty, [0-9A-Za-z-] only; prerelease numbers may not lead with 0.
    private static bool AreIdentifiers(ReadOnlySpan<char> text, bool checkLeadingZeros)
    {
        foreach (var range in text.Split('.'))
        {
            var part = text[range];
            if (part.Length == 0) return false;
            foreach (var c in part)
            {
                if (!char.IsAsciiLetterOrDigit(c) && c != '-') return false;
            }
            if (checkLeadingZeros && part.Length > 1 && part[0] == '0' && !part.ContainsAnyExceptInRange('0', '9')) return false;
        }
        return true;
    }

    internal static int Compare(string a, string b)
    {
        var left = Parts(a);
        var right = Parts(b);
        for (var i = 0; i < 3; i++)
        {
            var comparison = CompareNumeric(left.Core[i], right.Core[i]);
            if (comparison != 0) return comparison;
        }
        if (left.Pre.Length == 0 || right.Pre.Length == 0)
            return (left.Pre.Length == 0).CompareTo(right.Pre.Length == 0);
        for (var i = 0; i < Math.Min(left.Pre.Length, right.Pre.Length); i++)
        {
            var comparison = CompareIdentifier(left.Pre[i], right.Pre[i]);
            if (comparison != 0) return comparison;
        }
        return left.Pre.Length.CompareTo(right.Pre.Length);
    }

    private static (string[] Core, string[] Pre) Parts(string version)
    {
        var parsed = ParseTag(version) ?? throw new ArgumentException("Expected a SemVer version.", nameof(version));
        var split = parsed.Split('-', 2);
        return (split[0].Split('.'), split.Length == 1 ? [] : split[1].Split('.'));
    }

    private static bool IsNumeric(string text) => text.Length > 0 && text.All(char.IsAsciiDigit);

    private static int CompareNumeric(string a, string b) =>
        a.Length == b.Length ? string.CompareOrdinal(a, b) : a.Length.CompareTo(b.Length);

    private static int CompareIdentifier(string a, string b)
    {
        var leftNumeric = IsNumeric(a);
        var rightNumeric = IsNumeric(b);
        if (leftNumeric && rightNumeric) return CompareNumeric(a, b);
        if (leftNumeric != rightNumeric) return leftNumeric ? -1 : 1;
        return string.CompareOrdinal(a, b);
    }
}
