namespace DotCharter.Mcp.Tools;

/// <summary>
///     <c>compare_arrangements</c>: one list, in time order, of where the picked arrangements differ in sections and
///     phrases (the rows <c>compare_structure</c> gives), FHP anchors on their hardest levels, and tone changes (the
///     tones <c>compare_tones</c> gives), plus how many places of each kind agree.
/// </summary>
internal static partial class McpCompareTools
{
    public static object Arrangements(IMcpOpenChart chart, CompareArgs args)
    {
        var set = McpArrangementSet.Open(chart, args.Arrangements, 2);
        var (structure, sameMarkers) = StructureRows(set);
        var (anchors, sameAnchors) = AnchorRows(set);
        var (tones, sameTones) = ToneRows(set);
        var rows = structure
            .Concat(anchors.Select(r => (r.Position, Kind: 2, Row: (object)new { kind = "anchor", at = set.Pos(r.Position), anchors = r.Anchors })))
            .Concat(tones.Select(r => (r.Position, Kind: 3, Row: (object)new { kind = "tone", at = set.Pos(r.Position), tones = r.Tones })))
            .OrderBy(r => r.Position).ThenBy(r => r.Kind).Select(r => r.Row).ToList();
        var agreeing = new { structure = sameMarkers, anchors = sameAnchors, tones = sameTones };
        return set.Page("differences", rows, args.Cursor, MaxRows, new() { ["agreeing"] = agreeing });
    }

    /// <summary>The anchor places of the hardest levels where the picked arrangements disagree (fret and width, or null), and how many agree.</summary>
    private static (List<(FractionalPosition Position, List<object?> Anchors)> Rows, int Agreeing) AnchorRows(McpArrangementSet set)
    {
        var byArrangement = set.Picked.Select(p => (ChartLevels.Hardest(p.Arrangement)?.Anchors ?? [])
            .GroupBy(a => a.Position).ToDictionary(g => g.Key, g => ((int Fret, int Width)?)(g.First().Fret, g.First().Width))).ToList();
        var rows = new List<(FractionalPosition, List<object?>)>();
        var agreeing = 0;
        foreach (var position in byArrangement.SelectMany(d => d.Keys).Distinct().Order())
        {
            var values = byArrangement.Select(d => d.GetValueOrDefault(position)).ToList();
            if (values.All(v => v == values[0])) agreeing++;
            else rows.Add((position, [.. values.Select(v => v is { } a ? (object)new { fret = a.Fret, width = a.Width } : null)]));
        }

        return (rows, agreeing);
    }
}
