using DotCharter.Services.Export.Preview;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Mcp.Tools;

/// <summary>One tone by its key, or every project tone when the key is left out.</summary>
internal sealed record ToneExportArgs(string? Key = null);

/// <summary>
///     <c>get_tone_export_preview</c>: every project tone as the game will read it (<see cref="ToneExportPreview" />),
///     the list the Tone designer's "In the game" section shows. Nothing is written.
/// </summary>
internal static class McpToneExportPreviewTool
{
    public static object Read(IMcpOpenChart chart, ToneExportArgs args) => Read(chart, args, RsGearCatalog.Shared);

    internal static object Read(IMcpOpenChart chart, ToneExportArgs args, RsGearCatalog catalog)
    {
        var project = McpChartScope.RequireProject(chart);
        var tones = project.ToneDefinitions.Where(t => args.Key is null || string.Equals(t.Key, args.Key, StringComparison.Ordinal)).ToList();
        if (args.Key is not null && tones.Count == 0)
            throw new McpToolException($"the project has no tone with the key \"{args.Key}\"; call get_tones for the list");
        var entries = ToneExportPreview.Build(tones, catalog);
        return new Dictionary<string, object?>
        {
            ["count"] = entries.Count,
            ["problems"] = entries.Sum(e => e.ProblemCount),
            ["tones"] = entries.Select(Tone).ToList()
        };
    }

    private static Dictionary<string, object?> Tone(ToneExportPreviewEntry e)
    {
        var row = new Dictionary<string, object?> { ["key"] = e.Key, ["name"] = e.Name, ["problems"] = e.ProblemCount };
        if (!e.IsReadable)
        {
            row["readable"] = false;
            return row;
        }

        row["volumeDb"] = e.VolumeDb;
        row["gameVolumeDb"] = e.GameVolumeDb;
        if (e.IsVolumeClipped) row["volumeClipped"] = true;
        row["gear"] = e.Gear.Select(Gear).ToList();
        return row;
    }

    private static Dictionary<string, object?> Gear(ToneGearMapping g)
    {
        var row = new Dictionary<string, object?>
        {
            ["slot"] = g.Role is RsGearRole.Amp or RsGearRole.Cabinet ? Camel(g.Role.ToString()) : $"{Camel(g.Role.ToString())}{g.SlotIndex}",
            ["gear"] = g.GearKey
        };
        if (!g.IsMapped)
        {
            row["unmapped"] = g.UnmappedCode;
            return row;
        }

        row["gameGear"] = g.GameGearName;
        if (g.KnobChanges.Count > 0) row["knobs"] = g.KnobChanges.Select(Knob).ToList();
        return row;
    }

    private static Dictionary<string, object?> Knob(ToneKnobChange k)
    {
        var row = new Dictionary<string, object?>
        {
            ["knob"] = k.KnobKey,
            ["change"] = k.Kind == ToneKnobChangeKind.Clipped ? "clipped" : "dropped",
            ["code"] = k.Code,
            ["value"] = float.IsFinite(k.Value) ? k.Value : null
        };
        if (k.GameValue is { } held) row["gameValue"] = held;
        if (k.Min is { } min) row["min"] = min;
        if (k.Max is { } max) row["max"] = max;
        return row;
    }

    private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}
