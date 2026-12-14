using DotCharter.Services.Export.Rocksmith;

namespace DotCharter.Services.Editing.ChordShapes;

/// <summary>One chord of a hand shape, in time order, with the grip it plays.</summary>
/// <param name="Chord">The chord.</param>
/// <param name="Grip">The template the chord plays (or is about to play).</param>
/// <param name="Assigned">
///     True when the running flow is the one giving the chord this grip (an import, or Generate hand
///     shapes for a chord that had none). Only an assigned chord is ever repointed, so a chord a
///     charter already pointed at a template keeps it.
/// </param>
/// <param name="ShipsAsRepeat">
///     True when, with every chord on its named grip, the export would ship this chord as the game's repeat box
///     (<see cref="RepeatChords" />). Such a chord never gets the unnamed copy: the copy is another chord id to
///     the export, which would cost the repeat. It plays whatever the chord before it plays.
/// </param>
public readonly record struct ShapeChord(Chord Chord, ChordTemplate Grip, bool Assigned, bool ShipsAsRepeat = false);

/// <summary>The unnamed twins to add and the chords to repoint at them.</summary>
public sealed record RepeatedChordNamePlan(
    IReadOnlyList<ChordTemplate> Twins,
    IReadOnlyList<(Chord Chord, int TemplateId)> Repoints)
{
    public bool IsEmpty => Repoints.Count == 0;
}

/// <summary>
///     "Name only the first chord of a hand shape" (<c>AppConfig.NameOnlyFirstChordInHandShape</c>, on by
///     default): within one hand shape only the first chord shows its name. A later chord that plays the
///     same NAMED grip again points to an unnamed copy of it instead (same frets, fingers and flags, an
///     empty <see cref="ChordTemplate.Name" />, <see cref="ChordTemplate.Unnamed" /> so no automatic flow
///     names it back), reusing an unnamed twin the arrangement already holds. Every exporter writes an
///     empty name as empty, so the game draws that chord without a label, the way hand-made charts do.
///     <para>
///         Never at the cost of a repeat: a chord that would ship as the game's repeat box keeps the
///         template of the chord before it, because the copy is another chord id to the export and the game
///         would draw the full chord instead. The repeat box shows no name anyway. Only a later chord that is
///         not a repeat for another reason (a technique, a slide before it, and so on) gets the copy.
///     </para>
///     <para>
///         Runs only where a flow assigns grips: Guitar Pro import and Generate hand shapes. Loading a
///         project never runs it, and a chord that already played a template is never repointed.
///     </para>
/// </summary>
public static class RepeatedChordNames
{
    /// <summary>Whether repeated names are blanked under <paramref name="policy" />.</summary>
    public static bool IsEnabled(IChordNamingPolicy policy) => policy.NameOnlyFirstChordInHandShape;

    /// <summary>
    ///     The twins and repoints for <paramref name="shapes" /> (each one hand shape's chords in time order).
    ///     <paramref name="templates" /> are the arrangement's templates (plus any the flow is about to add),
    ///     searched for an unnamed twin before one is minted at <paramref name="nextId" /> and up.
    /// </summary>
    public static RepeatedChordNamePlan Plan(IReadOnlyCollection<ChordTemplate> templates,
        IEnumerable<IReadOnlyList<ShapeChord>> shapes, int nextId)
    {
        var twins = new List<ChordTemplate>();
        var twinOf = new Dictionary<ChordTemplate, ChordTemplate>(ReferenceEqualityComparer.Instance);
        var repoints = new List<(Chord, int)>();
        foreach (var shape in shapes)
        {
            var seen = new HashSet<ChordTemplate>(ReferenceEqualityComparer.Instance);
            ChordTemplate? previousGrip = null;
            var previousId = -1;
            foreach (var (chord, grip, assigned, shipsAsRepeat) in shape)
            {
                var id = grip.Id;
                if (!seen.Add(grip) && assigned && !string.IsNullOrEmpty(grip.Name))
                {
                    // A repeat follows the chord before it, named or copy, so the export writes one id for both.
                    id = shipsAsRepeat
                        ? ReferenceEquals(previousGrip, grip) ? previousId : grip.Id
                        : TwinOf(grip, templates, twins, twinOf, ref nextId).Id;
                    if (id != grip.Id) repoints.Add((chord, id));
                }

                previousGrip = grip;
                previousId = id;
            }
        }

        return new RepeatedChordNamePlan(twins, repoints);
    }

    private static ChordTemplate TwinOf(ChordTemplate grip, IReadOnlyCollection<ChordTemplate> templates,
        List<ChordTemplate> twins, Dictionary<ChordTemplate, ChordTemplate> twinOf, ref int nextId)
    {
        if (twinOf.TryGetValue(grip, out var twin)) return twin;
        twin = FindTwin(templates, grip) ?? FindTwin(twins, grip);
        if (twin == null)
        {
            twin = MintTwin(grip, nextId++);
            twins.Add(twin);
        }

        twinOf[grip] = twin;
        return twin;
    }

    /// <summary>
    ///     Applies <see cref="Plan" /> in place over <paramref name="level" />'s hand shapes: a chord belongs to
    ///     the shape whose span holds its start. The import path, where every chord is freshly assigned.
    /// </summary>
    public static void ApplyInPlace(Arrangement arrangement, ChartLevel level)
    {
        var byId = new Dictionary<int, ChordTemplate>();
        foreach (var template in arrangement.ChordTemplates) byId.TryAdd(template.Id, template);

        // Beats only time a repeat OUTSIDE a hand shape; every chord judged here sits inside one.
        var repeats = RepeatChords.Compute(arrangement.ChordTemplates, level.Notes, level.Chords, level.HandShapes, []);
        var shapes = new List<IReadOnlyList<ShapeChord>>();
        foreach (var shape in level.HandShapes)
        {
            var chords = new List<ShapeChord>();
            foreach (var chord in level.Chords)
            {
                if (chord.Position.CompareTo(shape.Position) < 0 || chord.Position.CompareTo(shape.EndPosition) >= 0) continue;
                if (byId.TryGetValue(chord.TemplateId, out var grip)) chords.Add(new ShapeChord(chord, grip, true, repeats.Contains(chord)));
            }

            shapes.Add(chords);
        }

        var nextId = arrangement.ChordTemplates.Count == 0 ? 0 : arrangement.ChordTemplates.Max(t => t.Id) + 1;
        var plan = Plan(arrangement.ChordTemplates, shapes, nextId);
        foreach (var twin in plan.Twins) arrangement.ChordTemplates.Add(twin);
        foreach (var (chord, id) in plan.Repoints) chord.TemplateId = id;
    }

    private static ChordTemplate? FindTwin(IEnumerable<ChordTemplate> templates, ChordTemplate grip)
    {
        foreach (var template in templates)
        {
            if (string.IsNullOrEmpty(template.Name) && template.GhostMask == grip.GhostMask && SameButName(template, grip))
                return template;
        }

        return null;
    }

    private static bool SameButName(ChordTemplate template, ChordTemplate grip)
    {
        var unnamed = grip.Clone();
        unnamed.Name = string.Empty;
        return template.Equals(unnamed);
    }

    private static ChordTemplate MintTwin(ChordTemplate grip, int id)
    {
        var twin = grip.Clone();
        twin.Id = id;
        twin.Name = string.Empty;
        twin.Unnamed = true;
        return twin;
    }
}
