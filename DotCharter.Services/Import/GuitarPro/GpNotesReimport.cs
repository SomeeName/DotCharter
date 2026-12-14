using DotCharter.Core.Linking;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Improvement;
using DotCharter.Services.State;
using DotCharter.Services.Parsing.GuitarPro;

namespace DotCharter.Services.Import.GuitarPro;

/// <summary>What kind of kept or dropped marker a re-import spot is about.</summary>
public enum GpReimportSpotKind
{
    /// <summary>A kept phrase now starts while a note of the new tab still rings.</summary>
    PhraseMidNote,

    /// <summary>A hand shape sat over notes the tab changed, so it was dropped (and the tab's own put in its place).</summary>
    HandShapeOverChangedNotes,

    /// <summary>A hand position covered notes the tab changed, so it was dropped (and the tab's own put in its place).</summary>
    AnchorOverChangedNotes
}

/// <summary>One spot to look at after a re-import: what, where, and on which measure (counted from 1).</summary>
public sealed record GpReimportSpot(GpReimportSpotKind Kind, FractionalPosition Position, int Measure)
{
    /// <summary>The spot as one English line, for the log and the MCP answer.</summary>
    public string Text => Kind switch
    {
        GpReimportSpotKind.PhraseMidNote => $"measure {Measure}: a phrase now starts while a note rings",
        GpReimportSpotKind.HandShapeOverChangedNotes => $"measure {Measure}: a hand shape was over changed notes and was made again",
        _ => $"measure {Measure}: a hand position no longer covered its notes and was made again"
    };
}

/// <summary>What a re-import did: notes that differ, markers kept and made again, and the spots to check.</summary>
public sealed record GpReimportReport(int SoundsChanged, int HandShapesKept, int HandShapesMade, int AnchorsKept,
    int AnchorsMade, int EasierLevels, IReadOnlyList<GpReimportSpot> Spots)
{
    /// <summary>The report as English lines: a summary, then one line per spot.</summary>
    public IReadOnlyList<string> Lines()
    {
        var lines = new List<string>
        {
            $"{SoundsChanged} notes or chord notes differ; hand shapes kept {HandShapesKept}, made again {HandShapesMade}; hand positions kept {AnchorsKept}, made again {AnchorsMade}"
        };
        if (EasierLevels > 0) lines.Add($"{EasierLevels} easier levels were rebuilt from the new hardest level");
        lines.AddRange(Spots.Select(s => s.Text));
        return lines;
    }
}

/// <summary>
///     Puts a Guitar Pro track's notes and chords into an arrangement that is already charted, and keeps the rest:
///     sections, phrases, tones, events and ignored findings are not touched. A note is unchanged when the tab has one
///     at the same time on the same string, with the same fret and the same techniques. A hand shape or hand position
///     stays only when every note it covers is unchanged; otherwise it is dropped and the tab's own markers fill that
///     place. The hardest level is the one replaced; easier levels are rebuilt from it
///     with the level generator.
/// </summary>
public static class GpNotesReimport
{
    /// <summary>
    ///     Lays the chosen track of <paramref name="parsed" /> onto <paramref name="project" />'s measures (bar N of the
    ///     score on measure N), as the measure-range import does. Returns null when the track is not in the score.
    /// </summary>
    public static Arrangement? Prepare(ChartProject project, GpImportResult parsed, int trackId, AppConfig config)
    {
        if (!parsed.ArrangementsByTrackId.TryGetValue(trackId, out var source)) return null;
        GpMeterGrid.OntoMeasures([source], parsed.Metadata.Bars, project.Beats, config.GpImportTimeSignatures);
        ChartSpacingEnforcer.EnforceArrangement(source, project.Beats, config);
        return source;
    }

    /// <summary>Replaces <paramref name="target" />'s notes and chords with <paramref name="source" />'s (already on the
    ///     project's measures) and says what it kept, made again and where to look.</summary>
    public static GpReimportReport Replace(IChordNamingPolicy policy, ChartProject project, Arrangement target, Arrangement source)
    {
        var easierBefore = target.Levels.Count - 1;
        var level = ChartLevels.Hardest(target);
        if (level == null)
        {
            level = new ChartLevel();
            target.Levels.Add(level);
        }

        var tab = ChartLevels.Hardest(source) ?? new ChartLevel();
        var measures = MeasureGrid.Build(project.Beats);
        int MeasureOf(FractionalPosition at) => Math.Max(1, measures.Count(m => m.Start <= at));

        var oldKeys = Keys(level);
        var newKeys = Keys(tab);
        var changed = oldKeys.Where(k => !newKeys.Contains(k)).Concat(newKeys.Where(k => !oldKeys.Contains(k)))
            .Select(k => k.Position).Distinct().OrderBy(p => p).ToList();
        bool ChangedWithin(FractionalPosition start, FractionalPosition? end) =>
            changed.Any(p => p >= start && (end is not { } e || p < e));

        var spots = new List<GpReimportSpot>();
        var created = new List<ChordTemplate>();
        var templateIds = new Dictionary<int, int>();
        int TemplateFor(int sourceId)
        {
            if (sourceId < 0) return sourceId;
            if (templateIds.TryGetValue(sourceId, out var id)) return id;
            var template = source.FindChordTemplate(sourceId);
            id = template == null ? -1 : ChordTemplateResolver.ResolveAuthored(target, template, created).Id;
            templateIds[sourceId] = id;
            return id;
        }

        // Hand shapes: the chart's stay over unchanged notes; the tab's fill the places the dropped ones held.
        var keptShapes = level.HandShapes.Where(s => !ChangedWithin(s.Position, s.EndPosition)).ToList();
        foreach (var shape in level.HandShapes.Except(keptShapes))
            spots.Add(new GpReimportSpot(GpReimportSpotKind.HandShapeOverChangedNotes, shape.Position, MeasureOf(shape.Position)));
        var madeShapes = tab.HandShapes.Where(s => ChangedWithin(s.Position, s.EndPosition) &&
            keptShapes.All(k => s.EndPosition <= k.Position || s.Position >= k.EndPosition)).ToList();
        foreach (var shape in madeShapes) shape.TemplateId = TemplateFor(shape.TemplateId);

        // Hand positions: one covers its notes up to the next one; a changed note there drops it.
        var anchors = level.Anchors.OrderBy(a => a.Position).ToList();
        var keptAnchors = new List<FretAnchor>();
        var madeAnchors = new List<FretAnchor>();
        for (var i = 0; i < anchors.Count; i++)
        {
            var start = anchors[i].Position;
            FractionalPosition? end = i + 1 < anchors.Count ? anchors[i + 1].Position : null;
            if (!ChangedWithin(start, end))
            {
                keptAnchors.Add(anchors[i]);
                continue;
            }

            spots.Add(new GpReimportSpot(GpReimportSpotKind.AnchorOverChangedNotes, start, MeasureOf(start)));
            var inside = tab.Anchors.Where(a => a.Position >= start && (end is not { } e || a.Position < e)).ToList();
            if (inside.All(a => a.Position != start) && FretAnchorLookup.InEffectAt([.. tab.Anchors.OrderBy(a => a.Position)], start) is { } carried)
                inside.Add(new FretAnchor(start, carried.Fret, carried.Width));
            madeAnchors.AddRange(inside);
        }

        // A phrase that starts while a note of the new tab rings, and did not before.
        foreach (var phrase in PhraseMarkers.All(target).Select(p => p.Position).Distinct())
        {
            if (RingsAcross(tab, phrase) && !RingsAcross(level, phrase))
                spots.Add(new GpReimportSpot(GpReimportSpotKind.PhraseMidNote, phrase, MeasureOf(phrase)));
        }

        var chords = tab.Chords.ToList();
        foreach (var chord in chords) chord.TemplateId = TemplateFor(chord.TemplateId);
        foreach (var template in created) target.ChordTemplates.Add(template);
        ReplaceAll(level.Notes, tab.Notes.OrderBy(n => n.Position));
        ReplaceAll(level.Chords, chords.OrderBy(c => c.Position));
        ReplaceAll(level.HandShapes, keptShapes.Concat(madeShapes).OrderBy(s => s.Position));
        ReplaceAll(level.Anchors, keptAnchors.Concat(madeAnchors).OrderBy(a => a.Position));

        var rebuilt = easierBefore > 0 ? RebuildEasierLevels(policy, project, target) : 0;

        target.MarkEdited();

        return new GpReimportReport(oldKeys.Count(k => !newKeys.Contains(k)) + newKeys.Count(k => !oldKeys.Contains(k)),
            keptShapes.Count, madeShapes.Count, keptAnchors.Count, madeAnchors.Count, rebuilt,
            [.. spots.OrderBy(s => s.Position)]);
    }

    /// <summary>Makes the easier levels again from the new hardest level, with the generator the levels menu uses, and
    ///     returns how many it made (0 when the generator could not).</summary>
    private static int RebuildEasierLevels(IChordNamingPolicy policy, ChartProject project, Arrangement target)
    {
        var count = target.Levels.Count;
        var owners = new GeneratedLevelOwners(target);
        var declared = target.ChordTemplates.ToList();
        var orphans = LevelTemplateOrphans.Capture(target);
        var made = new LevelGenerationService(policy).TryGenerate(target, count, project.Beats,
            songStyle: ArrangementFingeringStyle.OfSong(project, target));
        if (!made) return 0;
        owners.Apply(target);
        foreach (var orphan in orphans.Apply(target, declared)) ChordTemplateCollectionOps.RemoveInstance(target.ChordTemplates, orphan);
        return count - 1;
    }

    private readonly record struct SoundKey(FractionalPosition Position, int StringIndex, int Fret, string Techniques);

    private static HashSet<SoundKey> Keys(ChartLevel level)
    {
        var keys = new HashSet<SoundKey>();
        foreach (var note in level.Notes) keys.Add(Key(note.Position, note));
        foreach (var chord in level.Chords)
        {
            foreach (var note in chord.ChordNotes) keys.Add(Key(chord.Position, note));
        }

        return keys;
    }

    private static SoundKey Key(FractionalPosition position, IGuitarSound s) => new(position, s.StringIndex, s.Fret,
        $"{s.Mute}|{s.Hopo}|{s.Harmonic}|{s.BassPicking}|{s.Vibrato}|{s.Tremolo}|{s.LinkNext}|{s.SlideTo}|{s.UnpitchedSlide}|" +
        $"{s.SlideIn}|{s.SlideInFret}|{s.LeftHandTap}|{s.Accent}|{s.PickScrape}|" +
        string.Join(",", s.BendValues.Select(b => $"{b.Position}:{b.Step}")));

    private static bool RingsAcross(ChartLevel level, FractionalPosition at) =>
        level.Notes.Any(n => n.Position < at && n.Position + n.Sustain > at) ||
        level.Chords.Any(c => c.Position < at && c.EndPosition > at);

    private static void ReplaceAll<T>(IList<T> items, IEnumerable<T> replacement)
    {
        var all = replacement.ToList();
        items.Clear();
        foreach (var item in all) items.Add(item);
    }
}
