using DotCharter.Core.Diff;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>get_changes: the project revision to compare the chart with now, and a paging cursor.</summary>
internal sealed record ChangesArgs(long SinceRevision, string? Cursor = null);

/// <summary>
///     <c>get_changes</c>: what changed in the chart after a project revision, so the AI app sees how the charter
///     corrected its work. The copy kept at that revision (<see cref="ChartRevisionKeeper" />: kept on every apply and every
///     <c>get_project</c>) is diffed with a copy of the chart now, off the UI thread, by <see cref="ChartDiffEngine" />:
///     notes and chords per level, hand shapes, anchors, fret-hand mutes, markers, tone changes, the header; chord
///     templates by id (a fixed fingering is one changed template, not a change on every chord holding it); project tones
///     by key. The rows are net changes per spot: a note taken off one string and put on another at the same time
///     with the same pitch is one row, moved to the other string, not a removed note and an added one.
/// </summary>
internal sealed class McpChangesTool(IUiDispatcher ui, IMcpOpenChart chart, ChartRevisionKeeper revisions)
{
    /// <summary>The most rows one page lists.</summary>
    public const int MaxRows = 300;

    public async Task<object> ReadAsync(ChangesArgs args)
    {
        var (before, now) = await ui.InvokeAsync(() =>
        {
            var project = McpChartScope.RequireProject(chart);
            var kept = revisions.At(project.ProjectId, args.SinceRevision);
            if (kept is null && McpChartScope.EarlierRunReason(args.SinceRevision) is { } earlier) throw new McpToolException(earlier);
            if (kept is null)
            {
                var known = revisions.Revisions(project.ProjectId);
                throw new McpToolException($"revision {args.SinceRevision} is not kept (kept: {(known.Count == 0 ? "none" : string.Join(", ", known))}); " +
                    "a revision is kept when a proposal is applied and when get_project is read");
            }

            return (kept, ChartProjectCloner.Clone(project, retainIdentities: true));
        });
        var grid = new McpGrid(now.Beats);
        var rows = new List<Dictionary<string, object?>>();
        var unmatched = before.Arrangements.ToList();
        for (var index = 0; index < now.Arrangements.Count; index++)
        {
            var arrangement = now.Arrangements[index];
            var old = unmatched.FirstOrDefault(a => a.Name == arrangement.Name);
            if (old is null)
            {
                rows.Add(new() { ["change"] = "added", ["kind"] = "arrangement", ["arrangement"] = index, ["arrangementName"] = arrangement.Name });
                continue;
            }

            unmatched.Remove(old);
            rows.AddRange(ArrangementRows(grid, index, old, arrangement));
        }

        rows.AddRange(unmatched.Select(a => new Dictionary<string, object?> { ["change"] = "removed", ["kind"] = "arrangement", ["arrangementName"] = a.Name }));
        rows.AddRange(ToneRows(before, now));
        var page = McpPaging.Take(rows, args.Cursor, MaxRows);
        return new Dictionary<string, object?>
        {
            ["projectId"] = now.ProjectId,
            ["sinceRevision"] = args.SinceRevision,
            ["projectRevision"] = now.GetRevision(),
            ["added"] = rows.Count(r => (string?)r["change"] == "added"),
            ["removed"] = rows.Count(r => (string?)r["change"] == "removed"),
            ["changed"] = rows.Count(r => (string?)r["change"] == "changed"),
            ["total"] = page.Total,
            ["changes"] = page.Items,
            ["nextCursor"] = page.NextCursor
        };
    }

    private static IEnumerable<Dictionary<string, object?>> ArrangementRows(McpGrid grid, int index, Arrangement before, Arrangement now)
    {
        // The kept copy is never changed: diff a copy whose templates with a matching id are the new ones, so only the
        // template rows below report a changed grip.
        var old = ChartProjectCloner.CloneArrangement(before, retainIdentities: true);
        for (var i = 0; i < old.ChordTemplates.Count; i++)
        {
            if (now.ChordTemplates.FirstOrDefault(t => t.Id == old.ChordTemplates[i].Id) is { } same) old.ChordTemplates[i] = same.Clone();
        }

        var strings = ChartSoundFacts.StringCount(now);
        var result = ChartDiffEngine.Diff(old, now);
        var rows = new List<(FractionalPosition At, Dictionary<string, object?> Row)>();
        foreach (var level in result.Levels)
        {
            var moves = Moves(level.Entries, old, now);
            var movedTo = moves.Values.ToHashSet();
            foreach (var d in level.Entries.Where(d => !movedTo.Contains(d)))
            {
                rows.Add((d.Position, moves.TryGetValue(d, out var added)
                    ? MoveRow(grid, d.OldNote!, added.NewNote!, level.DifficultyIndex)
                    : SoundRow(grid, d, level.DifficultyIndex, old, now, strings)));
            }
        }

        foreach (var s in result.Structure.Where(s => s.Kind != ChartDiffElementKind.ChordTemplate))
            rows.Add((s.Position, StructureRow(grid, s)));
        foreach (var row in rows.OrderBy(r => r.At).Select(r => r.Row).Concat(TemplateRows(before, now, strings)))
        {
            row["arrangement"] = index;
            row["arrangementName"] = now.Name;
            yield return row;
        }
    }

    private static Dictionary<string, object?> SoundRow(McpGrid grid, ChartSoundDiff d, int level, Arrangement before, Arrangement now, int strings)
    {
        var row = Row(d.Change, McpArrangementSet.Camel(d.Kind));
        row["level"] = level;
        row["at"] = grid.Spell(d.Position);
        if (d.StringIndex >= 0) row["string"] = d.StringIndex;
        if (d.OldNote is { } oldNote) row["fromFret"] = oldNote.Fret;
        if (d.NewNote is { } newNote) row["toFret"] = newNote.Fret;
        if (d is { OldNote: { } fromNote, NewNote: { } toNote }) Fingers(row, fromNote, toNote);
        if (d.OldChord is { } oldChord) row["fromFrets"] = Frets(before, oldChord.TemplateId, strings);
        if (d.NewChord is { } newChord) row["toFrets"] = Frets(now, newChord.TemplateId, strings);
        if (d.ChangedFields.Count > 0) row["fields"] = d.ChangedFields;
        return row;
    }

    // A removed note and an added note at the same time on another string that sound the same pitch are one move, as the
    // charter made it. Each removed note takes the first such added note; the pitch is read on each side's own tuning.
    private static Dictionary<ChartSoundDiff, ChartSoundDiff> Moves(IReadOnlyList<ChartSoundDiff> entries, Arrangement before, Arrangement now)
    {
        var moves = new Dictionary<ChartSoundDiff, ChartSoundDiff>();
        var added = entries.Where(e => e is { Change: ChartDiffChange.Added, NewNote: not null }).ToList();
        foreach (var removed in entries.Where(e => e is { Change: ChartDiffChange.Removed, OldNote: not null }))
        {
            if (SoundingPitch.MidiFor(before, removed.StringIndex, removed.OldNote!.Fret) is not { } pitch) continue;
            var match = added.FirstOrDefault(a => a.Position == removed.Position && a.StringIndex != removed.StringIndex
                && SoundingPitch.MidiFor(now, a.StringIndex, a.NewNote!.Fret) == pitch);
            if (match is null) continue;
            added.Remove(match);
            moves[removed] = match;
        }

        return moves;
    }

    private static Dictionary<string, object?> MoveRow(McpGrid grid, GuitarNote from, GuitarNote to, int level)
    {
        var row = Row(ChartDiffChange.Changed, "note");
        row["level"] = level;
        row["at"] = grid.Spell(to.Position);
        row["fromString"] = from.StringIndex;
        row["toString"] = to.StringIndex;
        row["fromFret"] = from.Fret;
        row["toFret"] = to.Fret;
        row["samePitch"] = true;
        row["summary"] = $"moved from string {from.StringIndex} to string {to.StringIndex}, same pitch";
        Fingers(row, from, to);
        // The other fields the move changed: the old note put on the new string and fret, diffed with the new note.
        var moved = from.Clone();
        moved.StringIndex = to.StringIndex;
        moved.Fret = to.Fret;
        var rest = ChartDiffEngine.DiffLevel(new ChartLevel { Notes = [moved] }, new ChartLevel { Notes = [to] }).SelectMany(d => d.ChangedFields);
        var fields = new List<string> { "String" };
        if (from.Fret != to.Fret) fields.Add("Fret");
        fields.AddRange(rest);
        row["fields"] = fields;
        return row;
    }

    // A changed fretting-hand finger shows both fingers (-1: none), so a fixed fingering reads without a second read.
    private static void Fingers(Dictionary<string, object?> row, GuitarNote from, GuitarNote to)
    {
        if (from.LeftHandFinger == to.LeftHandFinger) return;
        row["fromFinger"] = from.LeftHandFinger;
        row["toFinger"] = to.LeftHandFinger;
    }

    private static Dictionary<string, object?> StructureRow(McpGrid grid, ChartStructureDiff s)
    {
        var row = Row(s.Change, s.Kind == ChartDiffElementKind.EventPoint ? "marker" : McpArrangementSet.Camel(s.Kind));
        if (s.DifficultyIndex >= 0) row["level"] = s.DifficultyIndex;
        if (s.Kind is not (ChartDiffElementKind.ArrangementHeader or ChartDiffElementKind.PhraseInfo)) row["at"] = grid.Spell(s.Position);
        row["label"] = s.Label;
        if (s.ChangedFields.Count > 0) row["fields"] = s.ChangedFields;
        return row;
    }

    // Templates by id: a new grip, one gone, or one whose frets, fingers, name or arpeggio flag changed.
    private static IEnumerable<Dictionary<string, object?>> TemplateRows(Arrangement before, Arrangement now, int strings)
    {
        foreach (var t in now.ChordTemplates)
        {
            var old = before.ChordTemplates.FirstOrDefault(o => o.Id == t.Id);
            if (old is not null && old.Equals(t)) continue;
            var row = Row(old is null ? ChartDiffChange.Added : ChartDiffChange.Changed, "chordTemplate");
            row["templateId"] = t.Id;
            row["name"] = t.Name;
            if (old is not null)
            {
                row["fields"] = TemplateFields(old, t);
                row["fromFrets"] = ChartSoundFacts.FretArray(old, strings);
                row["fromFingers"] = ChartSoundFacts.FingerArray(old, strings);
            }

            row["toFrets"] = ChartSoundFacts.FretArray(t, strings);
            row["toFingers"] = ChartSoundFacts.FingerArray(t, strings);
            yield return row;
        }

        foreach (var old in before.ChordTemplates.Where(o => now.ChordTemplates.All(t => t.Id != o.Id)))
        {
            var row = Row(ChartDiffChange.Removed, "chordTemplate");
            row["templateId"] = old.Id;
            row["name"] = old.Name;
            row["fromFrets"] = ChartSoundFacts.FretArray(old, strings);
            row["fromFingers"] = ChartSoundFacts.FingerArray(old, strings);
            yield return row;
        }
    }

    private static List<string> TemplateFields(ChordTemplate old, ChordTemplate now)
    {
        var fields = new List<string>();
        if (!MapEquality.SameEntries(old.Frets, now.Frets)) fields.Add("frets");
        if (!MapEquality.SameEntries(old.Fingers, now.Fingers)) fields.Add("fingers");
        if (old.Name != now.Name) fields.Add("name");
        if (fields.Count == 0) fields.Add("arpeggio");
        return fields;
    }

    // Project tones by key: defined, deleted, or changed (key, name or body).
    private static IEnumerable<Dictionary<string, object?>> ToneRows(ChartProject before, ChartProject now)
    {
        foreach (var tone in now.ToneDefinitions)
        {
            var old = before.ToneDefinitions.FirstOrDefault(o => o.Key == tone.Key);
            if (old is not null && ToneRevisions.Of(old) == ToneRevisions.Of(tone)) continue;
            var row = Row(old is null ? ChartDiffChange.Added : ChartDiffChange.Changed, "tone");
            row["tone"] = tone.Key;
            yield return row;
        }

        foreach (var old in before.ToneDefinitions.Where(o => now.ToneDefinitions.All(t => t.Key != o.Key)))
        {
            var row = Row(ChartDiffChange.Removed, "tone");
            row["tone"] = old.Key;
            yield return row;
        }
    }

    private static Dictionary<string, object?> Row(ChartDiffChange change, string kind) =>
        new() { ["change"] = McpArrangementSet.Camel(change), ["kind"] = kind };

    private static int[]? Frets(Arrangement arrangement, int templateId, int strings) =>
        arrangement.ChordTemplates.FirstOrDefault(t => t.Id == templateId) is { } template ? ChartSoundFacts.FretArray(template, strings) : null;
}
