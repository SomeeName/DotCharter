using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DotCharter.Services.Editing.Improvement;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>One place a held chart step reads and writes: an arrangement and whole measures, End exclusive.</summary>
public sealed record ChartOperationSpan(ChartArrangementTarget Arrangement, FractionalPosition Start, FractionalPosition End);

/// <summary>
///     Where a held chart-steps proposal works and what the chart held there when it was checked, so an edit
///     somewhere else does not turn it stale. Only steps that work on one arrangement over a range or at one spot have a
///     footprint; a step that moves the grid, changes the tempo, adds measures or silence, or works on a whole
///     arrangement or the whole project has none, and its proposal keeps the strict check on the project's revision. A
///     copy of edits over a range of measures has two spans: that range of the target and of the source.
///     The content is a hash of everything in the spans, widened to whole measures: every level's notes, chords,
///     anchors, hand shapes and fret-hand mutes there, the arrangement's events, tone changes and phrase iterations
///     there, the chord templates those chords and hand shapes use, the arrangement's tuning and capo, and the whole
///     beat grid (so any grid edit still counts as a change).
/// </summary>
public sealed record ChartOperationFootprint(IReadOnlyList<ChartOperationSpan> Spans, string Content)
{
    private static readonly JsonSerializerOptions Json = new() { ReferenceHandler = ReferenceHandler.IgnoreCycles };

    /// <summary>The footprint of <paramref name="steps" /> on <paramref name="project" />; null when any step works on the whole project.</summary>
    public static ChartOperationFootprint? Of(ChartProject project, IReadOnlyList<ChartOperationStep> steps)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(steps);
        var spans = new List<ChartOperationSpan>();
        foreach (var step in steps)
        {
            if (step is CopyEditsStep copy)
            {
                if (CopyEditsSpans(project, copy) is not { } copySpans) return null;
                spans.AddRange(copySpans.Select(s => WholeMeasures(project.Beats, s)));
                continue;
            }

            if (SpanOf(step) is not { } span) return null;
            spans.Add(WholeMeasures(project.Beats, span));
        }

        return spans.Count > 0 && ContentOf(project, spans) is { } content ? new ChartOperationFootprint(spans, content) : null;
    }

    /// <summary>The footprint of <paramref name="spans" /> as the project is now; null when an arrangement they name is gone.</summary>
    public static ChartOperationFootprint? Over(ChartProject project, IReadOnlyList<ChartOperationSpan> spans) =>
        ContentOf(project, spans) is { } content ? new ChartOperationFootprint(spans, content) : null;

    /// <summary>True when everything in the spans is as it was when the proposal was checked.</summary>
    public bool StillMatches(ChartProject project) =>
        ContentOf(project, Spans) is { } now && string.Equals(now, Content, StringComparison.Ordinal);

    /// <summary>
    ///     One footprint per step of <paramref name="steps" />, in order, each with the content of its spans part by part
    ///     (<see cref="ChartStepFootprint" />); null for a step that works on the whole project.
    /// </summary>
    public static IReadOnlyList<ChartStepFootprint?> PerStep(ChartProject project, IReadOnlyList<ChartOperationStep> steps)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(steps);
        return [.. steps.Select(step => StepSpans(project, step) is { } spans && PartsOf(project, spans) is { } parts ? new ChartStepFootprint(spans, parts) : null)];
    }

    /// <summary>
    ///     The content of <paramref name="spans" /> split into named parts (the beat grid, the tuning, and each kind of chart
    ///     item), each hashed on its own, so a change can be named; null when an arrangement they name is gone.
    /// </summary>
    public static IReadOnlyDictionary<string, string>? PartsOf(ChartProject project, IReadOnlyList<ChartOperationSpan> spans)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(spans);
        var parts = new SortedDictionary<string, StringBuilder>(StringComparer.Ordinal);
        StringBuilder Part(string name) => parts.TryGetValue(name, out var text) ? text : parts[name] = new StringBuilder();
        AppendGrid(Part(ChartStepFootprint.Grid), project);
        foreach (var span in spans)
        {
            if (span.Arrangement.Resolve(project) is not { } arrangement) return null;
            AppendSpan(Part, arrangement, span);
        }

        return parts.ToDictionary(p => p.Key, p => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(p.Value.ToString()))), StringComparer.Ordinal);
    }

    // The spans one step reads and writes, widened to whole measures; null when it works on the whole project.
    internal static List<ChartOperationSpan>? StepSpans(ChartProject project, ChartOperationStep step)
    {
        if (step is CopyEditsStep copy)
            return CopyEditsSpans(project, copy) is { } copySpans ? [.. copySpans.Select(s => WholeMeasures(project.Beats, s))] : null;
        return SpanOf(step) is { } span ? [WholeMeasures(project.Beats, span)] : null;
    }

    // The steps that work at one spot or over a range of one arrangement. Everything else (grid, tempo, measures,
    // silence, whole arrangements, project settings, imports) is whole-project. Paste writes somewhere else again.
    private static ChartOperationSpan? SpanOf(ChartOperationStep step) => step switch
    {
        PasteRangeStep => null,
        SetAnchorStep s => Between(s.Arrangement, s.At, s.At),
        MoveAnchorStep s => Between(s.Arrangement, s.At, s.MoveTo),
        RemoveAnchorStep s => Between(s.Arrangement, s.At, s.At),
        SetAnchorWidthStep s => Between(s.Arrangement, s.At, s.At),
        SetChordFretsStep s => Between(s.Arrangement, s.At, s.At),
        RemoveHandShapeStep s => Between(s.Arrangement, s.At, s.At),
        AddEventStep s => Between(s.Arrangement, s.At, s.At),
        EditEventStep s => Between(s.Arrangement, s.At, s.At),
        RemoveEventStep s => Between(s.Arrangement, s.At, s.At),
        MoveEventStep s => Between(s.Arrangement, s.At, s.To),
        AddPhraseStep s => Between(s.Arrangement, s.At, s.At),
        RemovePhraseStep s => Between(s.Arrangement, s.At, s.At),
        AddSectionStep s => Between(s.Arrangement, s.At, s.At),
        RemoveSectionStep s => Between(s.Arrangement, s.At, s.At),
        SetStructureStep { Replace: true } or SetStructureStep { Rows.Count: 0 } => null,
        SetStructureStep s => Between(s.Arrangement, s.Rows.Min(r => r.At), s.Rows.Max(r => r.At)),
        NotesStep s => NotesSpan(s),
        FixAllStep { From: { } from, To: { } to } s => Between(s.Arrangement, from, to),
        FixAllStep => null,
        _ => RangeOf(step)
    };

    // Every step over a range carries it as a ChordStepSpan named Span (the chord, note-range, shape, generator and
    // editor-tool steps), so one lookup covers them all, including steps added later.
    private static ChartOperationSpan? RangeOf(ChartOperationStep step) =>
        step.GetType().GetProperty("Span", typeof(ChordStepSpan))?.GetValue(step) is ChordStepSpan span
            ? Between(span.Arrangement, span.Start, span.End)
            : null;

    // A copy of edits over a range of measures reads that range of the source and writes it on the target, where the
    // easier levels are made again in every phrase the range touches; over the whole song it is whole-project.
    private static ChartOperationSpan[]? CopyEditsSpans(ChartProject project, CopyEditsStep step)
    {
        if (step.FromMeasure is null && step.ToMeasure is null) return null;
        if (CopyEditsCompatibility.OptionsOf(project, step) is not { } options) return null;
        if (step.To.Resolve(project) is not { } target) return null;
        var (phraseStart, phraseEnd) = PhraseLevelRebuild.Span(target, options.Start, options.End);
        var (writeStart, writeEnd) = Range(project, phraseStart, phraseEnd);
        var (readStart, readEnd) = Range(project, options.Start, options.End);
        return [Between(step.To, writeStart, writeEnd), Between(step.From, readStart, readEnd)];
    }

    // [start, end) as a span from its first to its last beat: WholeMeasures widens it to the bar line after that.
    private static (FractionalPosition Start, FractionalPosition End) Range(ChartProject project, FractionalPosition? start,
        FractionalPosition? end)
    {
        var first = start ?? FractionalPosition.Zero;
        var lastBeat = (end?.BeatId ?? project.Beats.Count) - 1;
        return (first, new FractionalPosition(Math.Max(lastBeat, first.BeatId)));
    }

    private static ChartOperationSpan? NotesSpan(NotesStep step)
    {
        var places = step.Edits.SelectMany(e => new[] { e.At, e.EndAt, e.NewAt, e.Through, e.PasteAt })
            .OfType<FractionalPosition>().ToList();
        return places.Count == 0 ? null : Between(step.Arrangement, places.Min(), places.Max());
    }

    private static ChartOperationSpan Between(ChartArrangementTarget arrangement, FractionalPosition a, FractionalPosition b) =>
        new(arrangement, FractionalPosition.Min(a, b), FractionalPosition.Max(a, b));

    // From the line of the measure the span starts in to the line of the measure after the one it ends in.
    private static ChartOperationSpan WholeMeasures(IList<BeatMarker> beats, ChartOperationSpan span)
    {
        if (beats.Count == 0) return span with { End = new FractionalPosition(span.End.BeatId + 1) };
        var first = Math.Clamp(span.Start.BeatId, 0, beats.Count - 1);
        while (first > 0 && !beats[first].IsMeasure) first--;
        var after = Math.Max(span.End.BeatId + 1, 1);
        while (after < beats.Count && !beats[after].IsMeasure) after++;
        return span with { Start = new FractionalPosition(Math.Min(first, span.Start.BeatId)), End = new FractionalPosition(after) };
    }

    // Null when an arrangement a span names is gone.
    private static string? ContentOf(ChartProject project, IReadOnlyList<ChartOperationSpan> spans)
    {
        var text = new StringBuilder();
        AppendGrid(text, project);
        foreach (var span in spans)
        {
            if (span.Arrangement.Resolve(project) is not { } arrangement) return null;
            AppendSpan(_ => text, arrangement, span);
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private static void AppendGrid(StringBuilder text, ChartProject project)
    {
        text.Append(project.IsBeatMapLocked).Append('|');
        foreach (var beat in project.Beats)
        {
            text.Append(beat.Time).Append(',').Append(beat.IsMeasure).Append(',').Append(beat.BeatsInMeasure).Append(',')
                .Append(beat.NoteDenominator).Append(',').Append(beat.Bpm).Append(',').Append(beat.IsAnchor).Append(';');
        }
    }

    // Each part goes to the text part(name) gives: one text for the whole hash, or one per part to name what changed.
    private static void AppendSpan(Func<string, StringBuilder> part, Arrangement arrangement, ChartOperationSpan span)
    {
        bool Inside(FractionalPosition at) => at >= span.Start && at < span.End;
        bool Overlaps(FractionalPosition from, FractionalPosition to) => from < span.End && to >= span.Start;

        var head = string.Concat("\n#", span.Arrangement.Index.ToString(CultureInfo.InvariantCulture), span.Start.ToString(), "-", span.End.ToString(), "|");
        part(ChartStepFootprint.Tuning).Append(head).Append(arrangement.Capo).Append(',').Append(arrangement.CentOffset).Append(',')
            .Append(arrangement.StringCount).Append(',').Append(string.Join(",", arrangement.TuningPitches.Select(p => p.Step)));
        var templates = new SortedSet<int>();
        foreach (var level in arrangement.Levels)
        {
            Append(part("notes").Append(head).Append("level"), level.Notes.Where(n => Overlaps(n.Position, n.EndPosition)));
            var chords = level.Chords.Where(c => Overlaps(c.Position, c.EndPosition)).ToList();
            Append(part("chords").Append(head).Append("level"), chords);
            Append(part("anchors").Append(head).Append("level"), level.Anchors.Where(a => Inside(a.Position)));
            var shapes = level.HandShapes.Where(h => Overlaps(h.Position, h.EndPosition)).ToList();
            Append(part("handShapes").Append(head).Append("level"), shapes);
            Append(part("fretHandMutes").Append(head).Append("level"), level.FretHandMutes.Where(m => Inside(m.Position)));
            foreach (var id in chords.Select(c => c.TemplateId).Concat(shapes.Select(h => h.TemplateId))) templates.Add(id);
        }

        Append(part("events").Append(head), arrangement.EventPoints.Where(e => Inside(e.Position)));
        Append(part("toneChanges").Append(head), arrangement.ToneChanges.Where(t => Inside(t.Position)));
        Append(part("phrases").Append(head), arrangement.PhraseIterations.Where(p => Inside(p.Position)));
        Append(part("chordTemplates").Append(head), arrangement.ChordTemplates.Where(t => templates.Contains(t.Id)));
    }

    // Sorted, so an undo that puts an item back at another place in its list is not a change.
    private static void Append<T>(StringBuilder text, IEnumerable<T> items)
    {
        text.Append('[');
        foreach (var item in items.Select(i => JsonSerializer.Serialize(i, Json)).Order(StringComparer.Ordinal)) text.Append(item).Append(';');
        text.Append(']');
    }
}

/// <summary>
///     One held step's footprint: the spans it reads and writes, widened to whole measures, and a hash of each part of
///     what the chart held there (<see cref="Grid" />, <see cref="Tuning" />, then notes, chords, anchors, handShapes,
///     fretHandMutes, events, toneChanges, phrases and chordTemplates), so a stale proposal can name what changed at its
///     steps.
/// </summary>
public sealed record ChartStepFootprint(IReadOnlyList<ChartOperationSpan> Spans, IReadOnlyDictionary<string, string> Parts)
{
    /// <summary>The part that holds the whole beat grid and its lock.</summary>
    public const string Grid = "beatGrid";

    /// <summary>The part that holds the arrangement's tuning, capo and string count.</summary>
    public const string Tuning = "tuning";

    /// <summary>The parts that changed on <paramref name="project" /> since, by name; null when an arrangement a span names is gone.</summary>
    public IReadOnlyList<string>? Changed(ChartProject project) =>
        ChartOperationFootprint.PartsOf(project, Spans) is { } now
            ? [.. Parts.Where(p => !now.TryGetValue(p.Key, out var hash) || !string.Equals(hash, p.Value, StringComparison.Ordinal)).Select(p => p.Key)]
            : null;
}
