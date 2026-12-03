using System.Globalization;
using System.Text;

namespace DotCharter.Mcp;

/// <summary>
///     Cuts a list into pages that keep one tool result under <see cref="MaxResultBytes" />. A page
///     ends at the item cap or when the next item would pass the byte budget, and then carries a
///     <c>nextCursor</c>. A cursor is tied to the arrangement revision it was read at: after an
///     edit it is refused, so a client never stitches two versions of the chart together.
/// </summary>
internal static class McpPaging
{
    /// <summary>The most bytes one tool result may have.</summary>
    public const int MaxResultBytes = 64 * 1024;

    /// <summary>The bytes the items of one page may take; the rest is left for the envelope.</summary>
    public const int ItemBudgetBytes = MaxResultBytes - 4 * 1024;

    /// <summary>The most sounds <c>get_sounds</c> returns per page.</summary>
    public const int MaxSounds = 500;

    /// <summary>The most findings <c>get_findings</c> returns per page.</summary>
    public const int MaxFindings = 200;

    /// <summary>The most items any other list returns per page.</summary>
    public const int MaxItems = 1000;

    /// <summary>One page of <paramref name="items" /> from <paramref name="cursor" /> on.</summary>
    public static McpPage<T> Take<T>(IReadOnlyList<T> items, string? cursor, long revision, int maxItems)
    {
        var offset = Offset(cursor, revision, items.Count);
        var page = new List<T>();
        var bytes = 0;
        var index = offset;
        for (; index < items.Count && page.Count < maxItems; index++)
        {
            var size = Encoding.UTF8.GetByteCount(McpJson.Text(items[index])) + 1;
            if (page.Count > 0 && bytes + size > ItemBudgetBytes) break;
            bytes += size;
            page.Add(items[index]);
        }

        var next = index < items.Count ? Cursor(revision, index) : null;
        return new McpPage<T>(page, items.Count, next);
    }

    private static string Cursor(long revision, int offset) =>
        string.Create(CultureInfo.InvariantCulture, $"r{revision}.{offset}");

    private static int Offset(string? cursor, long revision, int count)
    {
        if (cursor is null) return 0;
        var dot = cursor.IndexOf('.', StringComparison.Ordinal);
        if (!cursor.StartsWith('r') || dot < 2
            || !long.TryParse(cursor[1..dot], NumberStyles.None, CultureInfo.InvariantCulture, out var seen)
            || !int.TryParse(cursor[(dot + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var offset)
            || offset > count)
        {
            throw new McpToolException("the cursor is not one this server gave out; read again without it");
        }

        if (seen != revision)
            throw new McpToolException("the chart changed since this cursor was given out; read again without it");
        return offset;
    }
}

/// <summary>One page: its items, how many there are in all, and the cursor of the next page (null on the last).</summary>
internal sealed record McpPage<T>(IReadOnlyList<T> Items, int Total, string? NextCursor);
