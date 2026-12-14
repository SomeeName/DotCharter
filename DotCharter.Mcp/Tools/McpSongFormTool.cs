using DotCharter.Core.Linking;
using DotCharter.Services.Audio.SongForm;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     <c>get_song_form</c>: per measure, which pattern the chart plays (measures with the same pattern play the same in
///     every picked arrangement) and how loud each stem is; the passages that repeat; and suggested section starts where
///     the loudness jumps or a long repeat starts or ends (<see cref="SongFormReading" />). It reads stems already on disk
///     through <see cref="StemLoudnessReader" />, which keeps each decoded stem, and never separates. With <c>audio</c>, each
///     measure also says whether the vocal and guitar stems are present and counts each stem's onsets.
/// </summary>
internal sealed class McpSongFormTool(IUiDispatcher ui, IMcpOpenChart chart, StemLoudnessReader? stems = null)
{
    /// <summary>The answer when the song has no stems on disk.</summary>
    public const string NoStems = "this song has no stems on disk, so there is no loudness per stem; the patterns and repeats come from the chart alone. " +
                                  "Stems are never separated for this read; the charter can separate them in the app";

    /// <summary>How loud (dB) a vocal or guitar stem must be in a measure to count as present there; separation bleed stays below.</summary>
    public const double PresentDb = -40;

    private readonly StemLoudnessReader _stems = stems ?? new StemLoudnessReader();

    public async Task<object> ReadAsync(SongFormArgs args)
    {
        var (set, declared, projectPath, audioFile, measures) = await ui.InvokeAsync(() =>
        {
            var live = McpArrangementSet.Open(chart, args.Arrangements, 0);
            var copy = live.On(ChartProjectCloner.Clone(live.Project, retainIdentities: true));
            var stemList = live.Project.Stems.Select(s => new Stem { Name = s.Name, Path = s.Path, Offset = s.Offset }).ToList();
            return (copy, stemList, chart.ProjectPath, chart.AudioFile, MeasureGrid.Build(live.Project.Beats));
        });
        var count = measures.Count;
        var from = Math.Max(1, args.FromMeasure ?? 1);
        var to = Math.Min(count, args.ToMeasure ?? count);
        if (count == 0) throw new McpToolException("the chart has no measures");
        if (from > to) throw new McpToolException($"fromMeasure must not be after toMeasure, and the chart has {count} measures");

        return await Task.Run(() => Build(set, declared, projectPath, audioFile, measures, from, to, args.Audio == true));
    }

    private object Build(McpArrangementSet set, List<Stem> declared, string projectPath, string audioFile,
        IReadOnlyList<MeasureSpan> measures, int from, int to, bool audio)
    {
        var beats = set.Project.Beats;
        var spans = measures.Select(m => (StartMs: BeatMs(beats, m.StartBeat), EndMs: BeatMs(beats, m.EndBeat))).ToList();
        var content = set.Picked.Select(p => ContentIds(MeasureContentIndex.ForHardestLevel(p.Arrangement, beats, MeasureContentOptions.SoundsOnly), measures.Count)).ToList();
        var form = SongFormReading.Read(_stems, content, spans, declared, projectPath, audioFile);
        var read = form.Stems;
        var failed = form.Skipped;
        var patterns = form.Patterns;
        var vocals = audio ? read.FirstOrDefault(r => r.Name.Contains("vocal", StringComparison.OrdinalIgnoreCase)) : null;
        var guitar = audio ? read.FirstOrDefault(r => r.Name.Contains("guitar", StringComparison.OrdinalIgnoreCase)) : null;
        var rows = Enumerable.Range(from - 1, to - from + 1).Select(m => new
        {
            measure = m + 1,
            ms = Math.Round(spans[m].StartMs),
            pattern = patterns[m],
            loudnessDb = read.Count == 0 ? null : read.Select(r => r.Db[m]).ToArray(),
            vocals = vocals is null ? (bool?)null : vocals.Db[m] >= PresentDb,
            vocalsDb = vocals?.Db[m],
            guitar = guitar is null ? (bool?)null : guitar.Db[m] >= PresentDb,
            onsets = audio && read.Count > 0 ? read.Select(r => r.Onsets[m]).ToArray() : null
        }).ToList();

        var result = new Dictionary<string, object?>
        {
            ["projectId"] = set.Project.ProjectId,
            ["projectRevision"] = set.Revision,
            ["arrangements"] = set.Names,
            ["measureCount"] = measures.Count,
            ["stems"] = read.Select(r => r.Name).ToList(),
            ["repeats"] = form.Repeats.Select(r => new
            {
                fromMeasure = r.First + 1,
                toMeasure = r.First + r.Length,
                sameAsFrom = r.SameAs + 1,
                sameAsTo = r.SameAs + r.Length,
                measures = r.Length
            }).ToList(),
            ["boundaries"] = form.Starts.Select(b => new
            {
                measure = b.Measure + 1,
                ms = Math.Round(spans[b.Measure].StartMs),
                score = b.Score,
                loudnessChangeDb = b.LoudnessChangeDb,
                repeatEdge = b.RepeatEdge
            }).ToList(),
            ["measures"] = rows
        };
        // Present only when they say something, as the serializer leaves out null properties elsewhere.
        if (read.Count == 0) result["noStems"] = NoStems;
        if (failed.Count > 0) result["skippedStems"] = failed.Select(s => new { name = s.Name, reason = s.Reason }).ToList();
        return result;
    }

    /// <summary>One number per measure for what the arrangement plays there, 0 for nothing; equal numbers play the same.</summary>
    private static int[] ContentIds(MeasureContentIndex index, int count)
    {
        var ids = new Dictionary<MeasureContentKey, int>();
        var result = new int[count];
        for (var m = 0; m < count; m++)
        {
            var key = index.KeyFor(m);
            if (key.IsEmpty) continue;
            if (!ids.TryGetValue(key, out var id)) ids[key] = id = ids.Count + 1;
            result[m] = id;
        }

        return result;
    }

    /// <summary>A beat's time; past the last beat, one more beat at the last spacing.</summary>
    private static double BeatMs(IList<BeatMarker> beats, int beat)
    {
        if (beat < beats.Count) return beats[beat].Time;
        var last = beats[^1].Time;
        return beats.Count > 1 ? last + (last - beats[^2].Time) : last;
    }
}
