using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Tones;
using DotCharter.Services.Export.Rocksmith;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The tone read tools. Tones come from the open project only, and gear only from the catalogue the app ships
///     (<see cref="RsGearCatalog" />); nothing is read from a Rocksmith install. Runs on the UI thread.
/// </summary>
internal static class McpToneReader
{
    public static object Tones(IMcpOpenChart chart, TonesArgs args)
    {
        var project = McpChartScope.RequireProject(chart);
        var rows = project.ToneDefinitions.Select(t =>
        {
            var readable = RsToneJsonParser.TryParse(t.Json, out var tone);
            return new
            {
                key = t.Key,
                name = t.Name,
                revision = ToneRevisions.Of(t),
                volumeDb = tone?.VolumeDb,
                descriptors = tone?.ToneDescriptors,
                amp = tone?.Amp.GearKey,
                uses = ToneUses.Of(project, t).Count,
                readable
            };
        }).ToList();
        var page = McpPaging.Take(rows, args.Cursor, ToneRevisions.OfAll(project), McpPaging.MaxItems);
        return new
        {
            projectId = project.ProjectId,
            tones = page.Items,
            total = page.Total,
            undefinedKeys = ToneKeyEdits.Keys(project).Where(k => !k.IsDefined).Take(50).Select(k => k.Key).ToList(),
            nextCursor = page.NextCursor
        };
    }

    public static object Tone(IMcpOpenChart chart, ToneArgs args)
    {
        var project = McpChartScope.RequireProject(chart);
        var definition = project.ToneDefinitions.FirstOrDefault(t => string.Equals(t.Key, args.Key, StringComparison.Ordinal))
                         ?? throw new McpToolException($"the project has no tone with the key \"{args.Key}\"; call get_tones for the list");
        if (!RsToneJsonParser.TryParse(definition.Json, out var tone))
            throw new McpToolException($"the body of the tone \"{args.Key}\" cannot be read");
        var grid = new McpGrid(project.Beats);
        var uses = ToneUses.Of(project, definition);
        return new
        {
            projectId = project.ProjectId,
            key = definition.Key,
            name = definition.Name,
            revision = ToneRevisions.Of(definition),
            volumeDb = tone!.VolumeDb,
            descriptors = tone.ToneDescriptors,
            gear = tone.InSignalOrder().Select(g => new { slot = SlotOf(g), gear = g.GearKey, name = GearName(g.GearKey), knobs = g.KnobValues }).ToList(),
            useCount = uses.Count,
            uses = uses.Take(200).Select(u => new
            {
                arrangement = u.ArrangementIndex,
                arrangementName = u.ArrangementName,
                place = u.Place,
                at = u.Position is { } at ? grid.Spell(at) : null
            }).ToList()
        };
    }

    public static object GearCatalog(IMcpOpenChart chart, GearCatalogArgs args)
    {
        var project = McpChartScope.RequireProject(chart);
        var types = args.Type is { } only ? [only] : Enum.GetValues<McpGearType>();
        var rows = types.SelectMany(t => RsToneAuthoring.GearOptions(RsGearCatalog.Shared, TypeOf(t)).Select(g => (Type: t, Gear: g)))
            .Where(x => args.Keys is null || args.Keys.Contains(x.Gear.Key, StringComparer.Ordinal))
            .Where(x => Matches(x.Gear, args.Search))
            .Select(x => new
            {
                key = x.Gear.Key,
                name = x.Gear.Name,
                type = x.Type,
                category = x.Gear.Category,
                knobs = x.Gear.Knobs?.Select(k => new
                {
                    key = k.Key,
                    name = k.Name,
                    unit = k.UnitType,
                    min = k.MinValue,
                    max = k.MaxValue,
                    step = k.ValueStep,
                    @default = k.DefaultValue,
                    values = k.EnumValues
                })
            }).ToList();
        var page = McpPaging.Take(rows, args.Cursor, 0, McpPaging.MaxItems);
        return new
        {
            projectId = project.ProjectId,
            gear = page.Items,
            total = page.Total,
            // The rules are the same on every page, so only the first one carries them.
            rules = args.Cursor is null ? Rules() : null,
            nextCursor = page.NextCursor
        };
    }

    public static object Slots(IMcpOpenChart chart, StructureArgs args)
    {
        var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, null);
        var a = scope.Arrangement;
        var (toneBase, slots) = RsToneSlots.Resolve(a);
        var changes = a.ToneChanges.OrderBy(c => c.Position)
            .Select(c => new { position = scope.Pos(c.Position), tone = c.ToneName }).ToList();
        var page = McpPaging.Take(changes, args.Cursor, scope.Revision, McpPaging.MaxItems);
        return new
        {
            projectId = scope.Project.ProjectId,
            revision = scope.Revision,
            @base = a.ToneBase,
            a = a.ToneA,
            b = a.ToneB,
            c = a.ToneC,
            d = a.ToneD,
            exported = new { @base = toneBase, slots },
            toneChanges = page.Items,
            total = page.Total,
            nextCursor = page.NextCursor
        };
    }

    private static object Rules() => new
    {
        slots = new Dictionary<string, string[]>
        {
            ["amp"] = ["Amp"],
            ["cabinet"] = ["Cabinet"],
            ["pedal"] = [.. ToneGearSlotNames.All.Where(s => s.Contains("Pedal", StringComparison.Ordinal))],
            ["rack"] = [.. ToneGearSlotNames.All.Where(s => s.StartsWith("Rack", StringComparison.Ordinal))]
        },
        required = new[] { "Amp", "Cabinet" },
        volumeDb = new { min = RsToneAuthoring.MinVolumeDb, max = RsToneAuthoring.MaxVolumeDb },
        descriptors = RsToneAuthoring.Descriptors.Select(d => d.UIName).ToList(),
        maxDescriptors = 3,
        maxKeyLength = RsToneAuthoring.MaxKeyLength
    };

    private static bool Matches(RsGearData gear, string? search) => search is null ||
        new[] { gear.Name, gear.Key, gear.Category }.Any(t => t.Contains(search, StringComparison.OrdinalIgnoreCase));

    private static string GearName(string key) => RsGearCatalog.Shared.TryGetGear(key, out var gear) ? gear.Name : key;

    private static string SlotOf(RsGear gear) => gear switch
    {
        RsPedal pedal => $"{pedal.Role}{pedal.SlotIndex}",
        RsCab => "Cabinet",
        _ => "Amp"
    };

    private static RsGearType TypeOf(McpGearType type) => type switch
    {
        McpGearType.Amp => RsGearType.Amp,
        McpGearType.Cabinet => RsGearType.Cabinet,
        McpGearType.Pedal => RsGearType.Pedal,
        _ => RsGearType.Rack
    };
}
