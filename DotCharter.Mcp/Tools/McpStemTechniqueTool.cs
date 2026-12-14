using DotCharter.Analysis.Features;
using DotCharter.Services.Audio.Features;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     What <c>stem_technique_hints</c> reads: one arrangement (index AND name) on a level, the range, the stem and which
///     kinds of hint (default all; slap and pop only on a bass).
/// </summary>
internal sealed record StemTechniqueHintsArgs(int Arrangement, string ArrangementName, string Stem, int? Level = null, int? FromMeasure = null, int? ToMeasure = null,
    double? FromMs = null, double? ToMs = null, string[]? Kinds = null);

/// <summary>
///     <c>stem_technique_hints</c>: per struck note, the techniques the stem suggests: slides, hammer-ons and pull-offs,
///     bends and vibrato from its pitch curve (<see cref="StemPitchTechniques" />), accents and ghost notes from its attack
///     level against its phrase, and on a bass slaps and pops from a bright, sharp attack (<see cref="StemAttackTechniques" />).
///     Each hint has its evidence, a confidence, whether the chart already has the technique and the <c>notes</c> edit
///     that would add it; <c>step</c> gathers the edits of the hints the chart lacks, for propose_steps. One tool, not one
///     per kind: every kind reads the same notes, range and stem. Thin over the shared stem analysis
///     (<see cref="StemPitchTrackStore" />). Suggests, never edits; never separates stems.
/// </summary>
internal sealed class McpStemTechniqueTool(IUiDispatcher ui, IMcpOpenChart chart, StemPitchTrackStore tracks)
{
    /// <summary>The most hint rows one call returns.</summary>
    public const int MaxRows = 300;

    /// <summary>Every kind, in the order the answer lists them.</summary>
    public static readonly string[] AllKinds = ["slide", "legato", "bend", "vibrato", "accent", "ghost", "slap", "pop"];

    public async Task<object> ReadAsync(StemTechniqueHintsArgs args, CancellationToken cancellationToken = default)
    {
        var unknown = args.Kinds?.FirstOrDefault(k => !AllKinds.Contains(k));
        if (unknown is not null) throw new McpToolException($"unknown kind \"{unknown}\"; kinds are {string.Join(", ", AllKinds)}");

        var (scope, notes, marks, phrases, range, stems, projectPath, audioFile) = await ui.InvokeAsync(() =>
        {
            var s = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, args.Level);
            var r = s.Range(args.FromMeasure, args.ToMeasure, args.FromMs, args.ToMs);
            var phraseStarts = s.Arrangement.EventPoints.Where(e => e.Phrase.Length > 0).Select(e => s.Grid.Ms(e.Position)).Order().ToList();
            return (s, McpStemNoteCheckTool.StruckNotes(s), Marks(s), phraseStarts, r, McpStemSource.Declared(s.Project), chart.ProjectPath, chart.AudioFile);
        });

        var bass = ArrangementInstrument.IsBassPart(scope.Arrangement);
        var kinds = (args.Kinds is { Length: > 0 } asked ? AllKinds.Where(asked.Contains) : AllKinds.Where(k => bass || k is not ("slap" or "pop"))).ToList();
        if (!bass && kinds.Any(k => k is "slap" or "pop")) throw new McpToolException("slap and pop hints are for bass arrangements");

        return await Task.Run(() =>
        {
            var (source, stem) = McpStemSource.Load(tracks, args.Stem, stems, projectPath, audioFile, cancellationToken);
            var inRange = notes.Where(n => range.Contains(n.At.Ms)).ToList();
            var read = inRange.Select(n => new StemTechniqueNote(n.At.Ms, n.EndMs, n.Midi, n.String, n.Others.Count > 0, phrases.Count(p => p <= n.At.Ms))).ToList();
            var hints = new List<StemTechniqueHint>();
            if (kinds.Any(k => k is "slide" or "legato" or "bend" or "vibrato")) hints.AddRange(StemPitchTechniques.Find(stem, read));
            if (kinds.Any(k => k is "accent" or "ghost")) hints.AddRange(StemAttackTechniques.Dynamics(stem, read));
            if (kinds.Any(k => k is "slap" or "pop")) hints.AddRange(StemAttackTechniques.SlapPop(stem, read, ChartSoundFacts.StringCount(scope.Arrangement)));
            var rows = hints.Where(h => kinds.Contains(Name(h.Kind))).OrderBy(h => inRange[h.Note].At.Ms).ThenBy(h => inRange[h.Note].String).ThenBy(h => h.Kind)
                .Select(h => Row(h, inRange, marks)).ToList();
            var listed = rows.Take(MaxRows).ToList();
            var edits = Merge(listed.Where(r => !r.Charted && r.Edit is not null).Select(r => r.Edit!));
            var arrangement = new { arrangement = scope.ArrangementIndex, arrangementName = scope.Arrangement.Name };
            return new
            {
                arrangement = scope.ArrangementIndex,
                arrangementName = scope.Arrangement.Name,
                level = scope.LevelIndex,
                revision = scope.Revision,
                stem = source.Name,
                bass,
                kinds,
                @checked = inRange.Count,
                counts = kinds.ToDictionary(k => k, k => rows.Count(r => r.Kind == k)),
                notCharted = rows.Count(r => !r.Charted),
                hints = listed.Select(r => r.Json).ToList(),
                step = edits.Count == 0 ? null : new { op = "notes", arrangement, level = scope.LevelIndex, edits },
                truncated = rows.Count > MaxRows ? rows.Count - MaxRows : (int?)null
            };
        }, cancellationToken);
    }

    private static string Name(StemTechniqueKind kind) => kind.ToString().ToLowerInvariant();

    private static HintRow Row(StemTechniqueHint hint, List<StruckNote> notes, Dictionary<(string, int), NoteMarks> marks)
    {
        var note = notes[hint.Note];
        var mark = marks.GetValueOrDefault((note.At.At, note.String)) ?? NoteMarks.None;
        var target = hint.Target is { } t ? notes[t] : null;
        var charted = hint.Kind switch
        {
            StemTechniqueKind.Slide => hint.Detail == "to" ? mark.SlideOut : mark.SlideIn,
            StemTechniqueKind.Legato => note.Legato,
            StemTechniqueKind.Bend => mark.Bend,
            StemTechniqueKind.Vibrato => mark.Vibrato,
            StemTechniqueKind.Accent => mark.Accent,
            StemTechniqueKind.Slap => mark.Slap,
            StemTechniqueKind.Pop => mark.Pop,
            _ => false
        };
        var techniques = Techniques(hint, note, target);
        var edit = techniques is null ? null : new Dictionary<string, object> { ["kind"] = "set", ["at"] = note.At.At, ["string"] = note.String, ["techniques"] = techniques };
        if (edit is not null && target is not null) edit["endAt"] = target.At.At;
        var kind = Name(hint.Kind);
        var json = new
        {
            at = note.At.At,
            ms = Math.Round(note.At.Ms, 1),
            @string = note.String,
            fret = note.Fret,
            note = McpAudioSource.NoteName(note.Midi),
            kind,
            detail = hint.Detail.Length == 0 ? null : hint.Detail,
            to = target is null ? null : new { at = target.At.At, fret = target.Fret },
            confidence = Math.Round(hint.Confidence, 2),
            evidence = hint.Evidence,
            charted,
            edit = charted ? null : edit
        };
        return new HintRow(kind, charted, edit, json);
    }

    // The techniques that would mark the hint on its note (a slide to the next note also links to it and, in the edit, lasts
    // until it); null when the chart has no mark for it (a ghost note) or it cannot
    // be placed (a bend on a note with no sustain).
    private static Dictionary<string, object>? Techniques(StemTechniqueHint hint, StruckNote note, StruckNote? target) => hint.Kind switch
    {
        StemTechniqueKind.Slide when target is not null => new() { ["slideTo"] = target.Fret, ["linkNext"] = true },
        StemTechniqueKind.Slide => new() { ["slideIn"] = hint.Detail == "from-below" ? "fromBelow" : "fromAbove" },
        StemTechniqueKind.Legato => new() { [hint.Detail == "hammer-on" ? "hammerOn" : "pullOff"] = true },
        StemTechniqueKind.Bend when note.EndMs - note.At.Ms >= 100 => new() { ["bendPoints"] = BendPoints(hint, note) },
        StemTechniqueKind.Vibrato => new() { ["vibrato"] = true },
        StemTechniqueKind.Accent => new() { ["accent"] = true },
        StemTechniqueKind.Slap => new() { ["slap"] = true },
        StemTechniqueKind.Pop => new() { ["pop"] = true },
        _ => null
    };

    // Up from slot 0 to the measured peak (in half steps, to the nearest quarter tone) and, for a release, back down at the end.
    private static List<object> BendPoints(StemTechniqueHint hint, StruckNote note)
    {
        var slot = (int)Math.Clamp(Math.Round(12 * hint.Evidence["peakMs"] / (note.EndMs - note.At.Ms)), 1, hint.Detail == "bend-release" ? 11 : 12);
        var step = Math.Clamp(Math.Round(hint.Evidence["peakCents"] / 50) / 2, 0.5, 6);
        List<object> points = [new { slot = 0, step = 0.0 }, new { slot, step }];
        if (hint.Detail == "bend-release") points.Add(new { slot = 12, step = 0.0 });
        return points;
    }

    // One edit per note: hints on the same note merge their techniques.
    private static List<Dictionary<string, object>> Merge(IEnumerable<Dictionary<string, object>> edits)
    {
        var merged = new List<Dictionary<string, object>>();
        foreach (var edit in edits)
        {
            var same = merged.FirstOrDefault(m => Equals(m["at"], edit["at"]) && Equals(m["string"], edit["string"]));
            if (same is null)
            {
                merged.Add(new Dictionary<string, object>(edit) { ["techniques"] = new Dictionary<string, object>((Dictionary<string, object>)edit["techniques"]) });
                continue;
            }

            var techniques = (Dictionary<string, object>)same["techniques"];
            foreach (var (key, value) in (Dictionary<string, object>)edit["techniques"]) techniques[key] = value;
        }

        return merged;
    }

    // Each single note's and chord note's technique marks, by spelling and string.
    private static Dictionary<(string, int), NoteMarks> Marks(McpChartScope scope)
    {
        var marks = new Dictionary<(string, int), NoteMarks>();
        foreach (var n in scope.Level.Notes)
        {
            marks[(scope.Grid.Spell(n.Position), n.StringIndex)] = new NoteMarks(n.SlideTo is not null || n.UnpitchedSlide, n.SlideIn != SlideInDirection.None, n.BendValues.Count > 0,
                n.Vibrato, n.Accent, n.BassPicking == BassPickingType.Slap, n.BassPicking == BassPickingType.Pop);
        }

        foreach (var c in scope.Level.Chords)
        {
            var at = scope.Grid.Spell(c.Position);
            foreach (var n in c.ChordNotes)
            {
                marks[(at, n.StringIndex)] = new NoteMarks(n.SlideTo is not null || n.UnpitchedSlide, n.SlideIn != SlideInDirection.None, n.BendValues.Count > 0,
                    n.Vibrato, n.Accent, n.BassPicking == BassPickingType.Slap, n.BassPicking == BassPickingType.Pop);
            }
        }

        return marks;
    }

    private sealed record NoteMarks(bool SlideOut, bool SlideIn, bool Bend, bool Vibrato, bool Accent, bool Slap, bool Pop)
    {
        public static NoteMarks None { get; } = new(false, false, false, false, false, false, false);
    }

    private sealed record HintRow(string Kind, bool Charted, Dictionary<string, object>? Edit, object Json);
}
