using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Selection;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     <c>get_selection</c>: what the charter has selected in the editor and what the Inspector shows, so the AI
///     app can resolve "this one". Read on the UI thread.
/// </summary>
internal static class McpSelectionReader
{
    /// <summary>The most items listed of each kind; past that, <c>more</c> says how many were left out.</summary>
    public const int MaxPerKind = 100;

    public static object Read(IMcpOpenChart chart)
    {
        var project = McpChartScope.RequireProject(chart);
        if (chart.ShownArrangement is not { } shown || project.Arrangements.IndexOf(shown) is var index && index < 0)
            return new { projectId = project.ProjectId, projectRevision = project.GetRevision(), arrangement = (object?)null, empty = true };
        var scope = McpChartScope.Open(chart, index, shown.Name, null);
        var selection = chart.Selection;
        var templates = new Dictionary<int, ChordTemplate>();
        foreach (var t in shown.ChordTemplates) templates.TryAdd(t.Id, t);
        var strings = ChartSoundFacts.StringCount(shown);
        var notes = selection?.SelectedNotes.OrderBy(n => n.Position).ToList() ?? [];
        var chords = selection?.SelectedChords.OrderBy(c => c.Position).ToList() ?? [];
        var shapes = selection?.SelectedHandShapes.OrderBy(h => h.Position).ToList() ?? [];
        var anchors = selection?.SelectedAnchors.OrderBy(a => a.Position).ToList() ?? [];
        var markers = selection?.SelectedEventPoints.OrderBy(e => e.Position).ToList() ?? [];
        var tones = selection?.SelectedTones.OrderBy(t => t.Position).ToList() ?? [];
        var starts = notes.Select(n => n.Position).Concat(chords.Select(c => c.Position)).Concat(shapes.Select(h => h.Position))
            .Concat(anchors.Select(a => a.Position)).Concat(markers.Select(e => e.Position)).Concat(tones.Select(t => t.Position)).ToList();
        var ends = notes.Select(n => n.Position + n.Sustain).Concat(chords.Select(c => c.Position + c.GetMaxSustain()))
            .Concat(shapes.Select(h => h.EndPosition)).Concat(starts).ToList();
        return new
        {
            projectId = project.ProjectId,
            projectRevision = project.GetRevision(),
            arrangement = scope.ArrangementIndex,
            arrangementName = shown.Name,
            level = scope.LevelIndex,
            revision = scope.Revision,
            empty = starts.Count == 0,
            from = starts.Count == 0 ? null : scope.Pos(starts.Min()),
            to = ends.Count == 0 ? null : scope.Pos(ends.Max()),
            inspected = Inspected(scope, selection, templates, strings),
            notes = Page(notes, n => new { at = scope.Grid.Spell(n.Position), @string = n.StringIndex, fret = n.Fret }),
            chords = Page(chords, c => new { at = scope.Grid.Spell(c.Position), templateId = c.TemplateId, name = Template(templates, c.TemplateId)?.Name }),
            handShapes = Page(shapes, h => new { from = scope.Grid.Spell(h.Position), to = scope.Grid.Spell(h.EndPosition), templateId = h.TemplateId }),
            anchors = Page(anchors, a => new { at = scope.Grid.Spell(a.Position), fret = a.Fret, width = a.Width }),
            markers = Page(markers, e => new { at = scope.Grid.Spell(e.Position), section = Blank(e.Section), phrase = Blank(e.Phrase) }),
            toneChanges = Page(tones, t => new { at = scope.Grid.Spell(t.Position), tone = t.ToneName })
        };
    }

    // What the Inspector shows: the one chord or note in focus, with its grip and the hand shape over it.
    private static object? Inspected(McpChartScope scope, ISelectionService? selection, Dictionary<int, ChordTemplate> templates, int strings)
    {
        if (selection is null) return null;
        var chord = selection.SelectedChord ?? (selection.SelectedChords.Count == 1 ? selection.SelectedChords[0] : null);
        if (chord is not null)
        {
            var template = Template(templates, chord.TemplateId);
            return new
            {
                type = "chord",
                at = scope.Pos(chord.Position),
                templateId = chord.TemplateId,
                name = template?.Name,
                frets = template is null ? null : ChartSoundFacts.FretArray(template, strings),
                fingers = template is null ? null : ChartSoundFacts.FingerArray(template, strings),
                handShape = Shape(scope, chord.Position)
            };
        }

        var note = selection.SelectedNote ?? (selection.SelectedNotes.Count == 1 ? selection.SelectedNotes[0] : null);
        if (note is not null)
            return new { type = "note", at = scope.Pos(note.Position), @string = note.StringIndex, fret = note.Fret, handShape = Shape(scope, note.Position) };
        if (selection.SelectedHandShapes.Count != 1) return null;
        var shape = selection.SelectedHandShapes[0];
        var held = Template(templates, shape.TemplateId);
        return new
        {
            type = "handShape",
            at = scope.Pos(shape.Position),
            to = scope.Grid.Spell(shape.EndPosition),
            templateId = shape.TemplateId,
            name = held?.Name,
            frets = held is null ? null : ChartSoundFacts.FretArray(held, strings),
            fingers = held is null ? null : ChartSoundFacts.FingerArray(held, strings)
        };
    }

    private static object? Shape(McpChartScope scope, FractionalPosition at) =>
        scope.Level.HandShapes.FirstOrDefault(h => h.Covers(at)) is { } h
            ? new { from = scope.Grid.Spell(h.Position), to = scope.Grid.Spell(h.EndPosition), templateId = h.TemplateId }
            : null;

    private static ChordTemplate? Template(Dictionary<int, ChordTemplate> templates, int id) => templates.GetValueOrDefault(id);

    private static string? Blank(string text) => string.IsNullOrEmpty(text) ? null : text;

    private static object? Page<T>(List<T> items, Func<T, object> row) =>
        items.Count == 0 ? null : new { count = items.Count, items = items.Take(MaxPerKind).Select(row).ToList(), more = items.Count > MaxPerKind ? items.Count - MaxPerKind : (int?)null };
}
