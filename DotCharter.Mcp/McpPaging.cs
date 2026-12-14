using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DotCharter.Mcp;

/// <summary>
///     Cuts a list into pages that keep one tool result under <see cref="MaxResultBytes" />. A page
///     ends at the item cap or when the next item would pass the byte budget, and then carries a
///     <c>nextCursor</c>. The cursor remembers the page it came with by content: where it started, how
///     many items it held, and a hash of the first item and of the whole page. The next call finds that
///     page again, even when an edit elsewhere moved it, and goes on right after it. When the page itself
///     changed (an edit inside it), the cursor is refused, so a client never stitches two versions of the
///     chart together.
/// </summary>
internal static class McpPaging
{
    /// <summary>
    ///     The most bytes one tool result may have. AI apps cut a tool answer at about 25,000 tokens, and chart JSON
    ///     (short keys, many numbers) can run under 2 bytes a token, so 40 KB stays under that.
    /// </summary>
    public const int MaxResultBytes = 40 * 1024;

    /// <summary>The bytes the items of one page may take when the envelope around them is small.</summary>
    public const int ItemBudgetBytes = MaxResultBytes - 4 * 1024;

    /// <summary>The most sounds <c>get_sounds</c> returns per page.</summary>
    public const int MaxSounds = 500;

    /// <summary>The most findings <c>get_findings</c> returns per page.</summary>
    public const int MaxFindings = 200;

    /// <summary>The most items any other list returns per page.</summary>
    public const int MaxItems = 1000;

    // Room for the nextCursor field and its value, which the envelope is measured without.
    private const int CursorReserveBytes = 128;

    /// <summary>One page of <paramref name="items" /> from <paramref name="cursor" /> on.</summary>
    public static McpPage<T> Take<T>(IReadOnlyList<T> items, string? cursor, int maxItems, int budgetBytes = ItemBudgetBytes)
    {
        var texts = new string?[items.Count];
        var (start, end, next) = Span(items.Count, cursor, maxItems, budgetBytes, i => texts[i] ??= McpJson.Text(items[i]));
        return new McpPage<T>([.. items.Skip(start).Take(end - start)], items.Count, next);
    }

    /// <summary>
    ///     One page of <paramref name="items" /> under <paramref name="name" /> after the fields of <paramref name="head" />,
    ///     then <c>total</c> and <c>nextCursor</c>. The items get what the head leaves of the result's bytes.
    /// </summary>
    public static Dictionary<string, object?> Page<T>(Dictionary<string, object?> head, string name, IReadOnlyList<T> items, string? cursor,
        int maxItems)
    {
        var result = new Dictionary<string, object?>(head) { ["total"] = items.Count, [name] = Array.Empty<T>() };
        var page = Take(items, cursor, maxItems, BudgetAround(McpJson.Text(result)));
        result[name] = page.Items;
        result["nextCursor"] = page.NextCursor;
        return result;
    }

    /// <summary>The bytes the items may take in a result whose other fields are <paramref name="envelopeText" />.</summary>
    public static int BudgetAround(string envelopeText) =>
        Math.Max(1, MaxResultBytes - Encoding.UTF8.GetByteCount(envelopeText) - CursorReserveBytes);

    /// <summary>
    ///     The page of a list of <paramref name="count" /> items (each item's JSON from <paramref name="text" />) that starts
    ///     after <paramref name="cursor" />'s page: its first index, the index after its last, and the next cursor.
    /// </summary>
    public static (int Start, int End, string? Next) Span(int count, string? cursor, int maxItems, int budgetBytes, Func<int, string> text)
    {
        var start = cursor is null ? 0 : Resume(cursor, count, text);
        var bytes = 0;
        var index = start;
        for (; index < count && index - start < maxItems; index++)
        {
            var size = Encoding.UTF8.GetByteCount(text(index)) + 1;
            if (index > start && bytes + size > budgetBytes) break;
            bytes += size;
        }

        return (start, index, index < count ? Cursor(start, index - start, text) : null);
    }

    private static string Cursor(int start, int count, Func<int, string> text) =>
        string.Create(CultureInfo.InvariantCulture, $"p{start}.{count}.{ItemHash(text(start)):x16}.{PageHash(start, count, text):x16}");

    /// <summary>
    ///     Where the page after the cursor's page starts now: the cursor's page is looked for where it was, then
    ///     anywhere its first item is, nearest first.
    /// </summary>
    private static int Resume(string cursor, int itemCount, Func<int, string> text)
    {
        var parts = cursor.Split('.');
        if (parts.Length != 4 || !parts[0].StartsWith('p')
            || !int.TryParse(parts[0][1..], NumberStyles.None, CultureInfo.InvariantCulture, out var start)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count < 1
            || !ulong.TryParse(parts[2], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var first)
            || !ulong.TryParse(parts[3], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var whole))
        {
            throw new McpToolException("the cursor is not one this server gave out; read again without it");
        }

        var candidates = Enumerable.Range(0, Math.Max(0, itemCount - count + 1)).OrderBy(i => Math.Abs(i - start));
        foreach (var i in candidates)
        {
            if (ItemHash(text(i)) == first && PageHash(i, count, text) == whole) return i + count;
        }

        throw new McpToolException(
            "the page this cursor came from changed since it was read (an edit inside it); read that range again without the cursor");
    }

    private static ulong ItemHash(string text) => BinaryPrimitives.ReadUInt64LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static ulong PageHash(int start, int count, Func<int, string> text)
    {
        var hashes = new byte[count * sizeof(ulong)];
        for (var i = 0; i < count; i++) BinaryPrimitives.WriteUInt64LittleEndian(hashes.AsSpan(i * sizeof(ulong)), ItemHash(text(start + i)));
        return BinaryPrimitives.ReadUInt64LittleEndian(SHA256.HashData(hashes));
    }
}

/// <summary>One page: its items, how many there are in all, and the cursor of the next page (null on the last).</summary>
internal sealed record McpPage<T>(IReadOnlyList<T> Items, int Total, string? NextCursor);
