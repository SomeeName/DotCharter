using DotCharter.Services.Editing.FretAnchors;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The <c>find_marker_crossings</c> read: for each candidate marker position, what a phrase or section marker there
///     would cut through. That is every hand shape and every held note or chord note that starts before the position
///     and ends after it, and every link placement of the arrangement that runs across it. It also names the phrases
///     that would hold no note or chord, or would play without an FHP anchor of their own (finding E06), once markers stand
///     at all the candidates (the ones next to each position), so a client finds a clean place for its markers in one
///     call instead of by trial.
/// </summary>
internal static class McpCrossingsReader
{
    /// <summary>The most positions one call may ask about.</summary>
    public const int MaxPositions = 100;

    public static object Crossings(IMcpOpenChart chart, CrossingsArgs args)
    {
        var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, args.Level);
        if (args.Positions.Length is 0 or > MaxPositions)
            throw new McpToolException($"give 1 to {MaxPositions} positions");
        var candidates = args.Positions.Select(text => scope.Grid.TryParse(text, out var at)
            ? at
            : throw new McpToolException($"\"{text}\" is not a position on the grid; spell it measure.beat, with +n/d between beats")).ToList();
        var markers = scope.Arrangement.EventPoints.Where(e => e.Phrase.Length > 0).Select(e => e.Position)
            .Concat(candidates).Distinct().Order().ToList();
        var rows = candidates.Select(at => (object)new
        {
            at = scope.Grid.Spell(at),
            ms = scope.Grid.Ms(at),
            handShapes = scope.Level.HandShapes.Where(h => h.Position < at && at < h.EndPosition).OrderBy(h => h.Position)
                .Select(h => new { start = scope.Grid.Spell(h.Position), end = scope.Grid.Spell(h.EndPosition), templateId = h.TemplateId }).ToList(),
            heldNotes = Held(scope, at),
            linkPlacements = scope.Project.LinkGroups
                .SelectMany(g => g.Placements.Where(p => ReferenceEquals(p.Arrangement, scope.Arrangement) && p.Position < at && at < p.EndPosition)
                    .Select(p => new
                    {
                        groupId = g.Id,
                        group = g.Letter,
                        fromMeasure = scope.Grid.MeasureOf(p.Position),
                        toMeasure = scope.Grid.MeasureOf(new FractionalPosition(Math.Max(p.Position.BeatId, p.EndPosition.BeatId - 1)))
                    }))
                .ToList(),
            emptyPhrases = NextTo(scope, at, markers, anchorless: false),
            phrasesWithoutAnchor = NextTo(scope, at, markers, anchorless: true)
        }).ToList();
        return new Dictionary<string, object?>
        {
            ["projectId"] = scope.Project.ProjectId,
            ["arrangement"] = scope.ArrangementIndex,
            ["level"] = scope.LevelIndex,
            ["revision"] = scope.Revision,
            ["positions"] = rows
        };
    }

    /// <summary>The notes and chord notes sounding across <paramref name="at" />: started before it, sustained past it.</summary>
    private static List<object> Held(McpChartScope scope, FractionalPosition at)
    {
        static bool Across(FractionalPosition start, IGuitarSound n, FractionalPosition at) =>
            n.Sustain > FractionalPosition.Zero && start < at && at < start + n.Sustain;

        return
        [
            .. scope.Level.Notes.Where(n => Across(n.Position, n, at))
                .Select(n => (n.Position, (IGuitarSound)n, Chord: false))
                .Concat(scope.Level.Chords.SelectMany(c => c.ChordNotes.Where(n => Across(c.Position, n, at)).Select(n => (c.Position, (IGuitarSound)n, Chord: true))))
                .OrderBy(h => h.Position).ThenBy(h => h.Item2.StringIndex)
                .Select(h => (object)new
                {
                    at = scope.Grid.Spell(h.Position),
                    endAt = scope.Grid.Spell(h.Position + h.Item2.Sustain),
                    @string = h.Item2.StringIndex,
                    fret = h.Item2.Fret,
                    chord = h.Chord
                })
        ];
    }

    /// <summary>
    ///     The phrases next to <paramref name="at" /> (the one ending there and the one starting there, with markers at every
    ///     candidate and existing phrase) that would start no note or chord, or, with <paramref name="anchorless" />, that
    ///     would play but own no FHP anchor from their start to their first sound, so finding E06 would follow
    ///     (<see cref="PhraseStartAnchors" />). The end of the last phrase is null: the song's end.
    /// </summary>
    private static List<object> NextTo(McpChartScope scope, FractionalPosition at, List<FractionalPosition> markers, bool anchorless)
    {
        var index = markers.IndexOf(at);
        var found = new List<object>();
        foreach (var i in new[] { index - 1, index })
        {
            if (i < 0) continue;
            var start = markers[i];
            FractionalPosition? end = i + 1 < markers.Count ? markers[i + 1] : null;
            var first = PhraseStartAnchors.FirstSound(scope.Level, start, end);
            var hit = anchorless ? first is { } f && !PhraseStartAnchors.IsCovered(scope.Level, start, f) : first is null;
            if (!hit) continue;
            found.Add(new
            {
                start = scope.Grid.Spell(start),
                end = end is { } e ? scope.Grid.Spell(e) : null,
                firstSound = anchorless ? scope.Grid.Spell(first!.Value) : null
            });
        }

        return found;
    }
}

/// <summary>An arrangement, its level (the shown one when absent) and the candidate marker positions, as grid spellings.</summary>
internal sealed record CrossingsArgs(int Arrangement, string ArrangementName, string[] Positions, int? Level = null);
