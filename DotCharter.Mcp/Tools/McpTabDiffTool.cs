using DotCharter.Core.Diff;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Import.GuitarPro;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     <c>diff_tab</c>: a Guitar Pro track (the project's recorded tab, or the file at <c>path</c>) against an arrangement,
///     sound by sound on the arrangement's hardest level. The track is imported in memory the way the add-new import
///     places it (bar n on measure n) and diffed by <see cref="ChartDiffEngine" />, as <c>diff_arrangements</c> does; each
///     row gets a category. It changes nothing.
/// </summary>
internal sealed class McpTabDiffTool(IUiDispatcher ui, IMcpOpenChart chart, Func<AppConfig> config, IChordNamingPolicy naming)
{
    public async Task<object> ReadAsync(TabDiffArgs args)
    {
        var (set, projectPath, recorded, stored) = await ui.InvokeAsync(() =>
        {
            var live = McpArrangementSet.Open(chart, [args.Arrangement], 1);
            // The newest stored version of the arrangement's own file: what changed in the tab after the import.
            var newest = ProjectTabStore.ResolveNewest(live.Project, chart.ProjectPath, live.Picked[0].Arrangement)
                         ?? ProjectTabStore.Resolve(live.Project, chart.ProjectPath, null);
            var link = ProjectTabStore.LinkOf(live.Project, live.Picked[0].Arrangement);
            return (live.On(ChartProjectCloner.Clone(live.Project, retainIdentities: true)), chart.ProjectPath, live.Project.GpSourceFile,
                (Stored: newest, Link: link));
        });
        var (file, unavailable) = args.Path is { Length: > 0 } named
            ? (McpFilePaths.ExistingFile(projectPath, named), null)
            : stored.Stored != null ? (stored.Stored.Path, null)
            : McpTabTool.Recorded(recorded, projectPath);
        if (unavailable is not null) return new { unavailable };

        var project = set.Project;
        var arrangement = set.Picked[0].Arrangement;
        GpImportResult result;
        try
        {
            result = await Task.Run(() => ImportTrack(naming, file!, arrangement, args.Track ?? (args.Path is { Length: > 0 } ? null : stored.Link?.TrackId), config()));
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return new { unavailable = $"{Path.GetFileName(file)} could not be read as a Guitar Pro tab: {e.Message}" };
        }

        var outcome = GpAddNewImport.Apply(project, result, config(), replaceTempoMap: false);
        var tab = outcome.Imported[0];
        var (fromStrings, toStrings) = (ChartSoundFacts.StringCount(tab), ChartSoundFacts.StringCount(arrangement));
        var (tabCopy, chartCopy) = (ChartProjectCloner.CloneArrangement(tab, retainIdentities: true),
            ChartProjectCloner.CloneArrangement(arrangement, retainIdentities: true));
        McpAnalysisTools.KeepHardest(tabCopy);
        McpAnalysisTools.KeepHardest(chartCopy);

        var diffs = ChartDiffEngine.Diff(tabCopy, chartCopy).Levels.SelectMany(l => l.Entries).OrderBy(d => d.Position).ToList();
        var rows = Rows(set, diffs, tabCopy, chartCopy, fromStrings, toStrings);
        var counts = rows.GroupBy(r => (string)r.Row["category"]!).ToDictionary(g => g.Key, g => g.Count());
        return set.Page("differences", [.. rows.Select(r => r.Row)], args.Cursor, McpCompareTools.MaxRows, new()
        {
            ["file"] = Path.GetFileName(file),
            ["track"] = result.Arrangements.Count > 0 ? tab.Name : null,
            ["counts"] = counts,
            ["note"] = "from = the tab, to = the arrangement; missing = in the tab only, added = in the arrangement only"
        });
    }

    private static GpImportResult ImportTrack(IChordNamingPolicy naming, string file, Arrangement arrangement, int? track, AppConfig config)
    {
        var importer = new GpImporter(naming);
        var tracks = importer.GetAvailableTracks(file);
        var list = string.Join(", ", tracks.Select(t => $"{t.Id} \"{t.Name}\""));
        var pick = track is { } id ? tracks.FirstOrDefault(t => t.Id == id)
            : tracks.Count == 1 ? tracks[0]
            : tracks.FirstOrDefault(t => string.Equals(t.Name, arrangement.Name, StringComparison.OrdinalIgnoreCase));
        var chosen = pick ?? throw new McpToolException($"say which track with track; the file's tracks are {list}");
        var result = importer.ImportTracksWithMetadata(file, [chosen.Id], GpImportSettings.FromConfig(config).WithEveryMark());
        if (result.Arrangements.Count == 0) throw new McpToolException($"track {chosen.Id} has no notes the import can chart");
        return result;
    }

    /// <summary>
    ///     One row per difference. A note missing and one added at the same place is one other string or fret (other pitch when the
    ///     sound differs); one missing and one added on the same string and fret in the same measure is other rhythm.
    /// </summary>
    private static List<(FractionalPosition Position, Dictionary<string, object?> Row)> Rows(McpArrangementSet set,
        List<ChartSoundDiff> diffs, Arrangement tab, Arrangement chartArrangement, int fromStrings, int toStrings)
    {
        var rows = new List<(FractionalPosition, Dictionary<string, object?>)>();
        var removed = diffs.Where(d => d is { Kind: ChartDiffSoundKind.Note, Change: ChartDiffChange.Removed }).ToList();
        var added = diffs.Where(d => d is { Kind: ChartDiffSoundKind.Note, Change: ChartDiffChange.Added }).ToList();
        var paired = new HashSet<ChartSoundDiff>();

        foreach (var gone in removed)
        {
            var same = added.FirstOrDefault(a => !paired.Contains(a) && a.Position == gone.Position);
            if (same is null) continue;
            paired.Add(gone);
            paired.Add(same);
            var (o, n) = (gone.OldNote!, same.NewNote!);
            var samePitch = SoundingPitch.MidiFor(tab, o.StringIndex, o.Fret) == SoundingPitch.MidiFor(chartArrangement, n.StringIndex, n.Fret);
            rows.Add((gone.Position, Row(set, samePitch ? "otherStringFret" : "otherPitch", gone.Position,
                ("fromString", o.StringIndex), ("fromFret", o.Fret), ("toString", n.StringIndex), ("toFret", n.Fret))));
        }

        foreach (var gone in removed.Where(r => !paired.Contains(r)))
        {
            var o = gone.OldNote!;
            var moved = added.FirstOrDefault(a => !paired.Contains(a) && a.StringIndex == o.StringIndex && a.NewNote!.Fret == o.Fret
                                                  && set.Grid.MeasureOf(a.Position) == set.Grid.MeasureOf(gone.Position));
            if (moved is null) continue;
            paired.Add(gone);
            paired.Add(moved);
            var row = Row(set, "otherRhythm", gone.Position, ("string", o.StringIndex), ("fret", o.Fret));
            row["toAt"] = set.Pos(moved.Position);
            rows.Add((gone.Position, row));
        }

        foreach (var d in diffs.Where(d => !paired.Contains(d)))
        {
            var row = McpAnalysisTools.SoundRow(set, d, tab, chartArrangement, fromStrings, toStrings);
            row["category"] = Category(d);
            rows.Add((d.Position, row));
        }

        return [.. rows.OrderBy(r => r.Item1)];
    }

    private static string Category(ChartSoundDiff d)
    {
        if (d.Change == ChartDiffChange.Removed) return "missing";
        if (d.Change == ChartDiffChange.Added) return "added";
        var fields = d.ChangedFields;
        if (fields.Contains("Fret") || fields.Contains("Template") || fields.Contains("Notes")) return d.Kind == ChartDiffSoundKind.Note ? "otherPitch" : "otherChord";
        if (fields.Contains("Position") || fields.Contains("Sustain") || fields.Contains("NotationDuration")) return "otherRhythm";
        return "techniques";
    }

    private static Dictionary<string, object?> Row(McpArrangementSet set, string category, FractionalPosition at, params (string Key, object Value)[] facts)
    {
        var row = new Dictionary<string, object?> { ["category"] = category, ["at"] = set.Pos(at) };
        foreach (var (key, value) in facts) row[key] = value;
        return row;
    }
}
