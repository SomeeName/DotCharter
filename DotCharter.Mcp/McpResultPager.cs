using System.Text;
using System.Text.Json.Nodes;

namespace DotCharter.Mcp;

/// <summary>
///     Pages the answer of any read that has no paging of its own. While the answer fits under
///     <see cref="McpPaging.MaxResultBytes" /> and no cursor came with the call, it goes out unchanged. Otherwise its
///     longest list (by bytes, found anywhere in the answer's objects) is cut with <see cref="McpPaging" />: the answer
///     says which list in <c>paged</c> (its path and how many items it has in all) and carries <c>nextCursor</c>. The
///     cursor names that list, so the next call pages the same one, and it finds its page again by content like every
///     other cursor.
/// </summary>
internal static class McpResultPager
{
    // Between the list's path and the page part of a cursor; the page part never holds it.
    private const char PathEnd = '~';

    /// <summary>The answer <paramref name="text" />, cut to the page after <paramref name="cursor" /> when it has to be.</summary>
    public static string Fit(string text, string? cursor)
    {
        if (cursor is null && Encoding.UTF8.GetByteCount(text) <= McpPaging.MaxResultBytes) return text;
        if (JsonNode.Parse(text) is not JsonObject root) return text;

        var (path, pageCursor) = cursor is null ? (Longest(root), null) : Split(cursor);
        if (path is null) return text;
        var list = Find(root, path) ?? throw NotOurs();

        var items = list.Select(i => i?.ToJsonString(McpJson.Options) ?? "null").ToList();
        var parent = list.Parent!;
        var name = path[^1];
        parent[name] = new JsonArray();
        root["paged"] = new JsonObject { ["list"] = string.Join('.', path), ["total"] = items.Count };
        var (start, end, next) = McpPaging.Span(items.Count, pageCursor, McpPaging.MaxItems,
            McpPaging.BudgetAround(root.ToJsonString(McpJson.Options) + string.Join('.', path)), i => items[i]);

        parent[name] = new JsonArray([.. list.Skip(start).Take(end - start).Select(i => i?.DeepClone())]);
        root["nextCursor"] = next is null ? null : string.Join('.', path) + PathEnd + next;
        return root.ToJsonString(McpJson.Options);
    }

    // The path (property names from the root) of the list with the most bytes, or null when the answer holds no list.
    private static string[]? Longest(JsonObject root)
    {
        string[]? best = null;
        var bestBytes = 0;
        Walk(root, []);
        return best;

        void Walk(JsonObject node, List<string> at)
        {
            foreach (var (key, value) in node)
            {
                at.Add(key);
                if (value is JsonArray array && array.Count > 0)
                {
                    var bytes = Encoding.UTF8.GetByteCount(array.ToJsonString(McpJson.Options));
                    if (bytes > bestBytes) (best, bestBytes) = ([.. at], bytes);
                }
                else if (value is JsonObject child)
                {
                    Walk(child, at);
                }

                at.RemoveAt(at.Count - 1);
            }
        }
    }

    private static JsonArray? Find(JsonObject root, string[] path)
    {
        JsonNode? node = root;
        foreach (var key in path) node = node is JsonObject obj && obj.TryGetPropertyValue(key, out var child) ? child : null;
        return node as JsonArray;
    }

    private static (string[] Path, string Page) Split(string cursor)
    {
        var end = cursor.IndexOf(PathEnd, StringComparison.Ordinal);
        if (end < 1 || end == cursor.Length - 1) throw NotOurs();
        return (cursor[..end].Split('.'), cursor[(end + 1)..]);
    }

    private static McpToolException NotOurs() => new("the cursor is not one this server gave out for this read; read again without it");
}
