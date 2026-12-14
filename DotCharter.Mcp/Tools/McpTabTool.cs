using DotCharter.Core.Linking;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Import.GuitarPro;
using DotCharter.Services.Infrastructure.Storage;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     <c>get_tab</c>: the Guitar Pro tab the project was imported from, per chart measure (bar <c>i</c> as played lands on
///     measure <c>i</c>, as the add-new import put it there): each track's notes with their techniques, the tone switches
///     and the section or marker text (<see cref="GpTabReading" />), plus what the tab says about timing: each bar's time
///     signature, its tempos with the ramp flag and its audio sync point, and the audio track (its padding, and whether
///     the song audio is that track). It reads the file the import recorded
///     (the project's stored copy, <see cref="ProjectTabStore" />, else <see cref="ChartProject.GpSourceFile" />), or the one named by <c>path</c>; it changes nothing. The last tab read
///     is kept until its file changes.
/// </summary>
internal sealed class McpTabTool(IUiDispatcher ui, IMcpOpenChart chart, IChordNamingPolicy naming)
{
    /// <summary>The most measures one call lists.</summary>
    public const int MaxMeasures = 32;

    private readonly Lock _gate = new();
    private (string Key, GpTabReading Tab)? _last;

    public async Task<object> ReadAsync(TabArgs args)
    {
        var (recorded, projectPath, beats, audioFile, stored) = await ui.InvokeAsync(() =>
        {
            var project = chart.Project ?? throw new McpToolException("no chart is open");
            return (project.GpSourceFile, chart.ProjectPath, project.Beats.ToList(), chart.AudioFile,
                ProjectTabStore.Resolve(project, chart.ProjectPath, null));
        });

        // The project's own stored copy first; the old recorded path when it stored none.
        (string? Path, string? Unavailable) file = args.Path is { Length: > 0 } named ? (McpFilePaths.ExistingFile(projectPath, named), null)
            : stored != null ? (stored.Path, null)
            : Recorded(recorded, projectPath);
        if (file.Unavailable is { } reason) return new { unavailable = reason };

        var measures = MeasureGrid.Build(beats);
        if (measures.Count == 0) throw new McpToolException("the chart has no measures");
        var from = Math.Max(1, args.FromMeasure ?? 1);
        var to = Math.Min(measures.Count, Math.Min(args.ToMeasure ?? measures.Count, from + MaxMeasures - 1));
        if (from > to) throw new McpToolException($"fromMeasure must not be after toMeasure, and the chart has {measures.Count} measures");

        GpTabReading tab;
        object? audio;
        try
        {
            (tab, audio) = await Task.Run(() =>
            {
                var read = Read(file.Path!);
                return (read, AudioTrack(read.Metadata, file.Path!, projectPath, audioFile));
            });
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return new { unavailable = $"{Path.GetFileName(file.Path)} could not be read as a Guitar Pro tab: {e.Message}" };
        }

        return Build(tab, file.Path!, audio, beats, measures, from, to, args.ToMeasure);
    }

    /// <summary>
    ///     The tab's audio track: its padding in 44.1 kHz frames and in ms, how many sync points it has, and whether the
    ///     song audio is byte for byte that track (<see cref="GpTabAudio.MatchesTabAudio" />). Null when the tab has none.
    /// </summary>
    private static object? AudioTrack(GpImportMetadata meta, string tabPath, string projectPath, string audioFile)
    {
        if (meta.AudioOriginalSha1.Length == 0 && meta.AudioEntryPath.Length == 0 && meta.SyncPoints.Count == 0 && meta.AudioPaddingFrames == 0)
            return null;
        var folder = string.IsNullOrWhiteSpace(projectPath) ? null : Path.GetDirectoryName(projectPath);
        var song = string.IsNullOrWhiteSpace(audioFile) ? null : ProjectRelativePath.TryResolve(folder, audioFile);
        var songOnDisk = song != null && File.Exists(song);
        return new
        {
            framePadding = meta.AudioPaddingFrames,
            paddingMs = Math.Round(meta.AudioPaddingFrames * 1000.0 / GpBeatMapBuilder.SyncFramesPerSecond, 1),
            embedded = meta.AudioEntryPath.Length > 0 ? meta.AudioEntryPath : null,
            syncPoints = meta.SyncPoints.Count,
            matchesSongAudio = songOnDisk ? GpTabAudio.MatchesTabAudio(meta, tabPath, song) : (bool?)null,
            songAudio = songOnDisk ? null : "the song audio is not on disk, so it was not compared"
        };
    }

    private static object Build(GpTabReading tab, string file, object? audio, List<BeatMarker> beats, IReadOnlyList<MeasureSpan> measures,
        int from, int to, int? askedTo)
    {
        var rows = Enumerable.Range(from - 1, to - from + 1).Where(m => m < tab.Bars.Count).Select(m =>
        {
            var bar = tab.Bars[m];
            return new
            {
                measure = m + 1,
                ms = Math.Round(measures[m].StartBeat < beats.Count ? beats[measures[m].StartBeat].Time : 0),
                writtenBar = bar.WrittenBar,
                pass = bar.Pass > 1 ? bar.Pass : (int?)null,
                marker = bar.Marker.Length > 0 ? bar.Marker : null,
                timeSignature = bar.TimeSignature,
                tempos = bar.Tempos.Count > 0
                    ? bar.Tempos.Select(t => new { position = t.Position, beat = t.Beat, bpm = t.Bpm, linear = t.Linear }).ToList()
                    : null,
                sync = bar.Sync is { } sync
                    ? new { frameOffset = sync.FrameOffset, audioMs = sync.AudioMs, modifiedTempo = sync.ModifiedTempo, originalTempo = sync.OriginalTempo }
                    : null,
                tones = bar.Tones.Count > 0 ? bar.Tones.Select(t => new { track = t.Track, tone = t.Tone, beat = t.Beat }).ToList() : null,
                tracks = bar.Tracks.Select(t => new { track = t.Track, notes = t.Notes }).ToList()
            };
        }).ToList();
        var more = to < Math.Min(measures.Count, tab.Bars.Count) && (askedTo ?? int.MaxValue) > to;
        return new
        {
            file = Path.GetFileName(file),
            tracks = tab.Tracks,
            tabBars = tab.Bars.Count,
            audio,
            measureCount = measures.Count,
            note = tab.Bars.Count == measures.Count ? null
                : $"the tab has {tab.Bars.Count} bars as played and the chart {measures.Count} measures; bar n is listed on measure n, as the import placed it",
            nextFromMeasure = more ? to + 1 : (int?)null,
            measures = rows
        };
    }

    /// <summary>The tab the project recorded, resolved as any path out of a project file; or why there is none to read.</summary>
    internal static (string? Path, string? Unavailable) Recorded(string recorded, string projectPath)
    {
        if (string.IsNullOrWhiteSpace(recorded))
        {
            return (null, "this project does not record a Guitar Pro tab (it was not made by a Guitar Pro import, or by one " +
                          "older than this read); pass path with the .gp file to read one");
        }

        var folder = string.IsNullOrWhiteSpace(projectPath) ? null : Path.GetDirectoryName(projectPath);
        var full = ProjectRelativePath.TryResolve(folder, recorded);
        if (full != null && File.Exists(full)) return (full, null);
        var beside = ProjectRelativePath.TryResolve(folder, Path.GetFileName(recorded));
        if (beside != null && File.Exists(beside)) return (beside, null);
        return (null, $"the tab the project was imported from, {recorded}, is not on disk any more; pass path with the .gp file to read it");
    }

    private GpTabReading Read(string path)
    {
        var key = $"{Path.GetFullPath(path)}|{File.GetLastWriteTimeUtc(path).Ticks}|{new FileInfo(path).Length}";
        lock (_gate)
        {
            if (_last is { } last && last.Key == key) return last.Tab;
        }

        var tab = GpTabReading.Read(naming, path);
        lock (_gate) _last = (key, tab);
        return tab;
    }
}
