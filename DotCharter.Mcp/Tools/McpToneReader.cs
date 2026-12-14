using System.Xml;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Tones;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Services.Package.DcSong;
using DotCharter.Tone.Audio.Dsp.Tones;
using DotCharter.Tone.Diagnostics;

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
        var grid = new McpGrid(project.Beats);
        var rows = project.ToneDefinitions.Select(t =>
        {
            var readable = RsToneJsonParser.TryParse(t.Json, out var tone);
            var uses = ToneUses.Of(project, t);
            return new
            {
                key = t.Key,
                name = t.Name,
                revision = ToneRevisions.Of(t),
                volumeDb = tone?.VolumeDb,
                descriptors = tone?.ToneDescriptors,
                amp = tone?.Amp.GearKey,
                uses = uses.Count,
                unused = uses.Count == 0,
                usedIn = UsedIn(grid, uses),
                readable
            };
        }).ToList();
        var page = McpPaging.Take(rows, args.Cursor, McpPaging.MaxItems);
        return new
        {
            projectId = project.ProjectId,
            tones = page.Items,
            total = page.Total,
            undefinedKeys = ToneKeyEdits.Keys(project).Where(k => !k.IsDefined).Take(50).Select(k => k.Key).ToList(),
            nextCursor = page.NextCursor
        };
    }

    // Per arrangement: its index and name, the places that name the tone (base, slotA..D, starting, declared) and the
    // spelled positions of its tone changes (capped so a tone used everywhere stays short).
    private static object UsedIn(McpGrid grid, IReadOnlyList<ToneUse> uses) => uses.GroupBy(u => (u.ArrangementIndex, u.ArrangementName))
        .Select(g => new
        {
            arrangement = g.Key.ArrangementIndex,
            arrangementName = g.Key.ArrangementName,
            places = g.Where(u => u.Place != "toneChange").Select(u => u.Place).ToList(),
            toneChangeCount = g.Count(u => u.Place == "toneChange"),
            toneChanges = g.Where(u => u.Position is not null).Take(20).Select(u => grid.Spell(u.Position!.Value)).ToList()
        }).ToList();

    /// <summary>
    ///     The tones saved in another DotCharter project or song package (<see cref="DotCharterToneFiles" />, the Tone
    ///     designer's import), read off the UI thread. Read-only: the file is never opened as a project or written.
    /// </summary>
    public static async Task<object> OtherTonesAsync(IMcpOpenChart chart, IUiDispatcher ui, TonesArgs args)
    {
        var (path, tones) = await ReadOtherAsync(chart, ui, args.Project!);
        var rows = tones.Select(t =>
        {
            var readable = RsToneJsonParser.TryParse(t.Json, out var tone);
            return new { key = t.Key, name = t.Name, volumeDb = tone?.VolumeDb, descriptors = tone?.ToneDescriptors, amp = tone?.Amp.GearKey, readable };
        }).ToList();
        var page = McpPaging.Take(rows, args.Cursor, McpPaging.MaxItems);
        return new { project = path, tones = page.Items, total = page.Total, nextCursor = page.NextCursor };
    }

    /// <summary>One tone of another project or song package in full, as <see cref="Tone" /> reads it, without its uses.</summary>
    public static async Task<object> OtherToneAsync(IMcpOpenChart chart, IUiDispatcher ui, ToneArgs args)
    {
        var (path, tones) = await ReadOtherAsync(chart, ui, args.Project!);
        var definition = tones.FirstOrDefault(t => string.Equals(t.Key, args.Key, StringComparison.Ordinal))
                         ?? throw new McpToolException($"\"{args.Project}\" has no tone with the key \"{args.Key}\"; call get_tones with that project");
        if (!RsToneJsonParser.TryParse(definition.Json, out var tone))
            throw new McpToolException($"the body of the tone \"{args.Key}\" cannot be read");
        return new
        {
            project = path,
            key = definition.Key,
            name = definition.Name,
            volumeDb = tone!.VolumeDb,
            descriptors = tone.ToneDescriptors,
            gear = tone.InSignalOrder().Select(g => new { slot = SlotOf(g), gear = g.GearKey, name = GearName(g.GearKey), knobs = g.KnobValues }).ToList()
        };
    }

    /// <summary>
    ///     The tones of the user's other projects (the recent-projects list, never the open one) that match by name and
    ///     character: each with its chain, descriptors, the song and the arrangements using it. Projects it could not read
    ///     are named in <c>skipped</c>. Read-only.
    /// </summary>
    public static async Task<object> SearchOthersAsync(IMcpOpenChart chart, IUiDispatcher ui, Func<AppConfig>? config, SearchTonesArgs args)
    {
        var (known, open) = await ui.InvokeAsync(() => (
            (config?.Invoke().RecentProjects ?? []).Select(r => new KnownProject(r.Path, r.DisplayName)).ToList(), chart.ProjectPath));
        var found = await Task.Run(() => OtherProjectToneSearch.Search(known, args.Query, args.Character, open));
        var rows = found.Hits.Select(h => new
        {
            project = h.ProjectPath,
            song = h.Song,
            key = h.Tone.Key,
            name = h.Tone.Name,
            chain = h.Chain,
            descriptors = h.Descriptors,
            usedBy = h.UsedBy
        }).ToList();
        var page = McpPaging.Take(rows, args.Cursor, McpPaging.MaxItems);
        return new
        {
            tones = page.Items,
            total = page.Total,
            searched = known.Count,
            skipped = found.Notes.Select(n => new { project = n.ProjectPath, reason = n.Reason }).ToList(),
            nextCursor = page.NextCursor
        };
    }

    /// <summary>One tone of another project or song package, as saved, for a proposal that copies it.</summary>
    public static async Task<ToneDefinition> ImportableAsync(IMcpOpenChart chart, IUiDispatcher ui, string project, string key)
    {
        var (_, tones) = await ReadOtherAsync(chart, ui, project);
        return tones.FirstOrDefault(t => string.Equals(t.Key, key, StringComparison.Ordinal))
               ?? throw new McpToolException($"\"{project}\" has no tone with the key \"{key}\"; call get_tones with that project");
    }

    // A relative path is read from the open project's folder; only a .dcproj, .rscp or .dcsong is read.
    private static async Task<(string Path, IReadOnlyList<ToneDefinition> Tones)> ReadOtherAsync(IMcpOpenChart chart, IUiDispatcher ui, string project)
    {
        var path = await ui.InvokeAsync(() => McpFilePaths.ExistingFile(chart.ProjectPath, project));
        if (!DotCharterToneFiles.Handles(path))
            throw new McpToolException($"\"{project}\" is not a DotCharter project (.dcproj, .rscp) or song package (.dcsong)");
        try
        {
            return (path, await DotCharterToneFiles.ReadAsync(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or XmlException or DcSongReadException)
        {
            throw new McpToolException($"the tones of \"{project}\" cannot be read: {e.Message}");
        }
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
        var page = McpPaging.Take(rows, args.Cursor, McpPaging.MaxItems);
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
        var plan = ToneSlotPlanner.Plan(a);
        var changes = a.ToneChanges.OrderBy(c => c.Position)
            .Select(c => new { position = scope.Pos(c.Position), tone = c.ToneName }).ToList();
        var page = McpPaging.Take(changes, args.Cursor, McpPaging.MaxItems);
        return new
        {
            projectId = scope.Project.ProjectId,
            revision = scope.Revision,
            @default = a.ToneBase,
            tones = a.ToneNames.ToList(),
            exported = new { @base = plan.Base, slots = plan.Slots, unslotted = plan.Unslotted },
            toneChanges = page.Items,
            total = page.Total,
            nextCursor = page.NextCursor
        };
    }

    /// <summary>
    ///     Each tone change of an arrangement in time order: its index (what the tone-change steps name), position, time,
    ///     tone key, whether the arrangement declares the tone and whether the project defines it.
    /// </summary>
    public static object Changes(IMcpOpenChart chart, StructureArgs args)
    {
        var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, null);
        var a = scope.Arrangement;
        var rows = a.ToneChanges.OrderBy(c => c.Position).Select((c, i) =>
        {
            var at = scope.Pos(c.Position);
            return new
            {
                index = i,
                at = at.At,
                ms = at.Ms,
                tone = c.ToneName,
                declared = ChartToneNames.IsDeclared(a, c.ToneName),
                defined = scope.Project.ToneDefinitions.Any(d => ToneKeyEdits.Same(d.Key, c.ToneName))
            };
        }).ToList();
        var page = McpPaging.Take(rows, args.Cursor, McpPaging.MaxItems);
        return new
        {
            projectId = scope.Project.ProjectId,
            revision = scope.Revision,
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
