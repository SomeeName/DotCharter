using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Highway;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The <see cref="ArpeggioToGripStep" /> on the allow-list. Each arpeggio bar is cut where a string plays another fret
///     than the part before it, every part gets a normal template (an existing one with the same frets and fingers, else one
///     minted here once), and the bars go in through the highway's drag-and-drop commit. The plan is built once and the
///     actions keep the templates and bars they were given, so a redo writes the same objects again.
/// </summary>
internal sealed class ArpeggioToGripStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(ArpeggioToGripStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var grip = (ArpeggioToGripStep)step;
        var span = grip.Span;
        if (span.End < span.Start) return ChartOperationStepPlan.Refused(Codes.Malformed, "the range ends before it starts");
        if (ChordStepPlan.Resolve(project, span.Arrangement, span.Level, out var refusal) is not var (arrangement, level)) return refusal!;

        var templates = arrangement.ChordTemplates.ToDictionary(t => t.Id);
        var bars = level.HandShapes
            .Where(h => Touches(span, h) && templates.TryGetValue(h.TemplateId, out var t) && t.IsArpeggio)
            .OrderBy(h => h.Position).ToList();
        if (bars.Count == 0) return ChordStepPlan.Nothing(span, "no arpeggio hand shape");

        var minted = new List<ChordTemplate>();
        var added = new List<HandShape>();
        foreach (var bar in bars)
        {
            foreach (var (start, end, frets) in Parts(level, bar))
            {
                var template = Grip(arrangement, templates[bar.TemplateId], frets, minted);
                added.Add(new HandShape { Position = start, EndPosition = end, TemplateId = template.Id, Name = template.Name });
            }
        }

        var additional = new List<IChartAction>();
        if (minted.Count > 0) additional.Add(new AddChordTemplatesAction(arrangement.ChordTemplates, minted));
        return HandShapeBarCommit.Build(policy, project, arrangement, level, bars, added, additional, grip.Config) is { } action
            ? new ChartOperationStepPlan(action, added.Count, null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, "the hand shapes are already normal grips");
    }

    private static bool Touches(ChordStepSpan span, HandShape bar) =>
        span.Start == span.End ? bar.Position <= span.Start && span.Start < bar.EndPosition : bar.Position < span.End && bar.EndPosition > span.Start;

    /// <summary>The parts of <paramref name="bar" />: a new part starts where a string plays a fret the part so far does not.</summary>
    private static List<(FractionalPosition Start, FractionalPosition End, Dictionary<int, int> Frets)> Parts(ChartLevel level, HandShape bar)
    {
        var sounds = new List<(FractionalPosition At, int String, int Fret)>();
        foreach (var note in level.Notes.Where(n => bar.Covers(n.Position))) sounds.Add((note.Position, note.StringIndex, note.Fret));
        foreach (var chord in level.Chords.Where(c => bar.Covers(c.Position)))
        {
            foreach (var chordNote in chord.ChordNotes) sounds.Add((chord.Position, chordNote.StringIndex, chordNote.Fret));
        }

        var parts = new List<(FractionalPosition Start, Dictionary<int, int> Frets)>();
        foreach (var onset in sounds.GroupBy(s => s.At).OrderBy(g => g.Key))
        {
            var current = parts.Count == 0 ? null : parts[^1].Frets;
            var changes = current is not null && onset.Any(s => current.TryGetValue(s.String, out var fret) && fret != s.Fret);
            if (current is null || changes)
            {
                current = [];
                parts.Add((parts.Count == 0 ? bar.Position : onset.Key, current));
            }

            foreach (var (_, stringIndex, fret) in onset) current[stringIndex] = fret;
        }

        return [.. parts.Select((p, i) => (p.Start, i + 1 < parts.Count ? parts[i + 1].Start : bar.EndPosition, p.Frets))];
    }

    /// <summary>
    ///     The normal template for <paramref name="frets" />: one with the same frets and the source's fingers on those strings,
    ///     else a new one named like the source when it takes every string of it. The frets-only lookup answers where the source
    ///     does not play these frets.
    /// </summary>
    private ChordTemplate Grip(Arrangement arrangement, ChordTemplate source, Dictionary<int, int> frets, List<ChordTemplate> minted)
    {
        if (frets.Any(f => source.GetFret(f.Key) != f.Value)) return ChordTemplateResolver.Resolve(policy, arrangement, frets, ArpeggioFlavour.Plain, null, minted);

        var fingers = frets.Keys.Where(source.Fingers.ContainsKey).ToDictionary(k => k, k => source.Fingers[k]);
        foreach (var candidate in arrangement.ChordTemplates.Concat(minted))
        {
            if (!candidate.IsArpeggio && candidate.HasFrets(frets) && MapEquality.SameEntries(candidate.Fingers, fingers)) return candidate;
        }

        var template = new ChordTemplate { Name = frets.Count == source.Frets.Count ? source.Name : "", Fingers = fingers };
        foreach (var (stringIndex, fret) in frets) template.Frets[stringIndex] = fret;
        template.Id = arrangement.ChordTemplates.Concat(minted).Select(t => t.Id).DefaultIfEmpty(-1).Max() + 1;
        minted.Add(template);
        return template;
    }
}
