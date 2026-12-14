using DotCharter.Services.Editing.Tracks;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Highway;
using DotCharter.Services.Editing.HandShapes;
using DotCharter.Services.State;
using HandShape = DotCharter.Core.Domain.Guitar.HandShape;

namespace DotCharter.Services.Editing;

/// <summary>
///     Splits the hand shape covering a selected sound AT that sound: the
///     shape's tail becomes a second shape starting there, and the first one is
///     trimmed back to meet it.
///     <para>
///     The charting-workflow half of the let-ring
///     re-fret report: a bar drawn across a fret change declares the wrong fret
///     for everything after it (inspector E05), and the fix by hand was
///     delete-and-redraw-two. Select the note where the hand moves and press the
///     key instead.
///     </para>
///     <para>
///     The trimmed shape ends exactly ON the split position and the new one
///     starts there; the GAP between them is not computed here.
///     <c>ChartSpacingEnforcer</c> runs on every committed highway edit and
///     applies the same minimum distance every other shape gets, so hand-rolling
///     one here would be a second, divergent answer to a question the chart model
///     already answers.
///     </para>
///     <para>
///     A tail that plays exactly one chord's notes takes THAT chord's template while
///     <c>AppConfig.SyncHandShapeToChordTemplate</c> is on, so the bar and its chord do not end up on
///     two equal-fret templates (<see cref="ChordHandShapeSync.TemplateOfChordPlaying" />).
///     </para>
/// </summary>
public sealed class HandShapeSplitter
{
    private readonly IFingeringGenerationService _fingeringService;
    private readonly IHighwayEditingService _highwayEditingService;
    private readonly ISelectionService _selectionManager;
    private readonly IConfigurationService _configService;
    private readonly IAppLogger _logger;

    public HandShapeSplitter(
        IFingeringGenerationService fingeringService,
        IHighwayEditingService highwayEditingService,
        ISelectionService selectionManager,
        IConfigurationService configService,
        IAppLogger logger)
    {
        _configService = configService;
        _fingeringService = fingeringService;
        _highwayEditingService = highwayEditingService;
        _selectionManager = selectionManager;
        _logger = logger;
    }

    /// <summary>One shape's split: where its own end moves to, and the spans that
    /// become new shapes after it.</summary>
    public readonly record struct Split(
        HandShape Shape,
        FractionalPosition TrimmedEnd,
        IReadOnlyList<(FractionalPosition Start, FractionalPosition End)> NewSpans);

    /// <summary>
    ///     Pure: which shapes split, and where. A position only splits a shape it
    ///     falls STRICTLY inside — splitting at a shape's own start or end would
    ///     produce a zero-width shape and change nothing a charter can see, so
    ///     those are no-ops rather than errors. Several positions inside one shape
    ///     cut it into several pieces. Visible for testing.
    /// </summary>
    public static List<Split> ComputeSplits(
        IReadOnlyList<HandShape> shapes, IReadOnlyCollection<FractionalPosition> positions)
    {
        var splits = new List<Split>();
        if (shapes.Count == 0 || positions.Count == 0) return splits;

        foreach (var shape in shapes)
        {
            var inside = positions
                .Where(p => p.CompareTo(shape.Position) > 0 && p.CompareTo(shape.EndPosition) < 0)
                .Distinct()
                .OrderBy(p => p)
                .ToList();
            if (inside.Count == 0) continue;

            var spans = new List<(FractionalPosition Start, FractionalPosition End)>(inside.Count);
            for (var i = 0; i < inside.Count; i++)
                spans.Add((inside[i], i + 1 < inside.Count ? inside[i + 1] : shape.EndPosition));

            splits.Add(new Split(shape, inside[0], spans));
        }

        return splits;
    }

    /// <summary>Cuts shapes around excluded sounds, retaining pieces containing ordinary notes or chords.</summary>
    internal static List<HandShape> ExcludeSounds(IReadOnlyList<HandShape> shapes,
        IReadOnlyCollection<FractionalPosition> remainingSounds, IReadOnlyCollection<FractionalPosition> excluded)
    {
        var result = new List<HandShape>();
        foreach (var shape in shapes)
        {
            var cuts = excluded.Where(shape.Covers).ToHashSet();
            foreach (var position in excluded.Where(shape.Covers))
            {
                var next = remainingSounds.Where(p => shape.Covers(p) && p > position)
                    .DefaultIfEmpty(shape.EndPosition).Min();
                cuts.Add(next);
            }

            var split = ComputeSplits([shape], cuts).FirstOrDefault();
            var spans = Enumerable.Repeat(
                    (Start: shape.Position, End: split.Shape == null ? shape.EndPosition : split.TrimmedEnd), 1)
                .Concat(split.Shape == null ? [] : split.NewSpans);
            foreach (var (start, end) in spans)
            {
                if (excluded.Any(p => p.IsWithin(start, end)) ||
                    !remainingSounds.Any(p => p.IsWithin(start, end)))
                {
                    continue;
                }
                var piece = shape.Clone();
                piece.Position = start;
                piece.EndPosition = end;
                result.Add(piece);
            }
        }

        return result;
    }

    public void SplitAtSelection(TrackEditorContext track)
    {
        var positions = new HashSet<FractionalPosition>();
        foreach (var note in _selectionManager.SelectedNotes) positions.Add(note.Position);
        foreach (var chord in _selectionManager.SelectedChords) positions.Add(chord.Position);

        if (positions.Count == 0)
        {
            _logger.Info(AppLogCategory.Editing, "SplitHandShape skipped: no notes or chords selected.");
            return;
        }

        var splits = ComputeSplits(track.HandShapes, positions);
        if (splits.Count == 0)
        {
            _logger.Info(AppLogCategory.Editing,
                "SplitHandShape skipped: nothing selected sits strictly inside a hand shape.");
            return;
        }

        var plan = PlanSplits(_fingeringService, _configService.LoadAppConfig().SyncHandShapeToChordTemplate,
            track.Arrangement, track.Notes, track.Chords, splits);
        var newTemplates = plan.NewTemplates;
        var replaced = plan.Replaced;
        var added = plan.Added;
        var additional = new List<IChartAction>();
        if (newTemplates.Count > 0)
            additional.Add(new AddChordTemplatesAction(track.Arrangement.ChordTemplates, newTemplates));

        _highwayEditingService.CommitHandShapeDragAndDrop(
            [], [],
            [], [],
            replaced, added,
            [], [],
            additional);

        _logger.Info(AppLogCategory.Editing,
            $"SplitHandShape split {replaced.Count} hand shape(s) into {added.Count} " +
            $"(new templates={newTemplates.Count}) on track '{track.Arrangement.Name}'.");
    }

    /// <summary>What a split replaces and adds, and the templates the tails need.</summary>
    internal readonly record struct SplitPlan(List<HandShape> Replaced, List<HandShape> Added, List<ChordTemplate> NewTemplates);

    /// <summary>
    ///     The head of each split shape keeps its template; a tail with playable sounds gets the grip of its span. Shared by
    ///     <see cref="SplitAtSelection" /> and the split-hand-shape chart step, so both write the same bars.
    /// </summary>
    internal static SplitPlan PlanSplits(IFingeringGenerationService fingeringService, bool syncToChords, Arrangement arrangement,
        IReadOnlyList<GuitarNote> notes, IReadOnlyList<Chord> chords, IReadOnlyList<Split> splits)
    {
        var newTemplates = new List<ChordTemplate>();
        var replaced = new List<HandShape>();
        var added = new List<HandShape>();
        var nextTemplateId = fingeringService.NextTemplateId(arrangement);

        foreach (var split in splits)
        {
            replaced.Add(split.Shape);

            // The head keeps the original template: its content did not change,
            // and re-deriving it would silently re-shape a bar the charter did
            // not ask about.
            var head = split.Shape.Clone();
            head.EndPosition = split.TrimmedEnd;
            added.Add(head);

            foreach (var (start, end) in split.NewSpans)
            {
                var tail = split.Shape.Clone();
                tail.Position = start;
                tail.EndPosition = end;
                // A tail with playable sounds gets a new grip for its span.
                if (ResolveTemplateId(fingeringService, syncToChords, arrangement, notes, chords, start, end, newTemplates, ref nextTemplateId) is { } templateId)
                {
                    tail.TemplateId = templateId;
                    tail.GhostMask = null;
                }
                added.Add(tail);
            }
        }

        return new SplitPlan(replaced, added, newTemplates);
    }

    private static int? ResolveTemplateId(IFingeringGenerationService fingeringService, bool syncToChords, Arrangement arrangement,
        IReadOnlyList<GuitarNote> notes, IReadOnlyList<Chord> chords, FractionalPosition start, FractionalPosition end,
        List<ChordTemplate> newTemplates, ref int nextTemplateId)
    {
        var seed = fingeringService.BuildTemplateForRange(arrangement, notes, chords, start, end);
        if (seed == null) return null;

        // A tail that is exactly one chord's notes belongs on THAT chord's template, so the bar and its
        // chord stay on one template instead of the first equal-fret one a lookup meets.
        if (syncToChords && ChordHandShapeSync.TemplateOfChordPlaying(arrangement, chords, start, end, seed) is { } playing)
            return playing.Id;

        // Re-check against templates already queued in this batch so two spans
        // with the same shape share one template (the ChordTemplate rule: shared,
        // deduped by shape, never mutated in place).
        var existing = fingeringService.FindEquivalentTemplate(arrangement, seed)
                       ?? newTemplates.FirstOrDefault(t => t.Equals(seed));
        if (existing != null) return existing.Id;

        seed.Id = nextTemplateId++;
        newTemplates.Add(seed);
        return seed.Id;
    }

    /// <summary>Cuts out replacement spans using the editor's split boundaries, retaining
    /// only outside pieces that cover a surviving sound. Destination templates stay attached.</summary>
    internal static List<HandShape> RetainOutsideSpans(IReadOnlyList<HandShape> shapes,
        IReadOnlyList<HandShape> replacements, IReadOnlyList<FractionalPosition> survivingSoundPositions)
    {
        var occupied = replacements.Where(h => h.EndPosition > h.Position).ToArray();
        var boundaries = occupied.SelectMany(h => new[] { h.Position, h.EndPosition }).ToArray();
        var splits = ComputeSplits(shapes, boundaries).ToDictionary(s => s.Shape);
        var retained = new List<HandShape>();
        foreach (var shape in shapes)
        {
            var spans = new List<(FractionalPosition Start, FractionalPosition End)>();
            if (splits.TryGetValue(shape, out var split))
            {
                spans.Add((shape.Position, split.TrimmedEnd));
                spans.AddRange(split.NewSpans);
            }
            else
            {
                spans.Add((shape.Position, shape.EndPosition));
            }

            foreach (var (start, end) in spans)
            {
                if (occupied.Any(h => h.Position < end && h.EndPosition > start)) continue;
                if (!survivingSoundPositions.Any(position => position >= start && position < end)) continue;
                var piece = shape.Clone();
                piece.Position = start;
                piece.EndPosition = end;
                retained.Add(piece);
            }
        }
        return retained;
    }
}
