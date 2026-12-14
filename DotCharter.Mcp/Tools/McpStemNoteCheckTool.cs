using DotCharter.Analysis.Features;
using DotCharter.Services.Audio.Features;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     What <c>check_stem_notes</c> checks: one arrangement (index AND name) on a level (the shown one when left out),
///     the range (measures or ms, the whole chart when left out), the stem, how long after each attack it listens
///     (<c>delayMs</c>), how near the strongest peak a note must be to count as heard (<c>presentDb</c>), how far a
///     pluck may sit from its note (<c>pluckToleranceMs</c>), how far off a pluck makes a note late or early
///     (<c>offsetThresholdMs</c>) and whether every note gets a row or only the flagged ones.
/// </summary>
internal sealed record StemNoteCheckArgs(int Arrangement, string ArrangementName, string Stem, int? Level = null, int? FromMeasure = null, int? ToMeasure = null,
    double? FromMs = null, double? ToMs = null, double? DelayMs = null, double? PresentDb = null, bool? All = null, double? PluckToleranceMs = null, double? OffsetThresholdMs = null);

/// <summary>
///     <c>check_stem_notes</c>: every struck note of an arrangement against a stem: its pitch (ok, octave, pitch, silent),
///     the pluck heard at it and the pluck's offset, plus the median offset per 40 s, which shows a beat map that drifts.
///     A pluck beyond <c>offsetThresholdMs</c> is told apart as the note's own (<c>note</c>) or its whole measure's
///     (<c>bar</c>, the beat map is off there; <see cref="StemTimingCheck" />), with an early/late summary per section.
///     Thin over the shared stem analysis (<see cref="StemPitchTrackStore" />, computed once per stem file and options),
///     the pure <see cref="StemNoteCheck" /> and <see cref="StemPlucks" />. The stem's plucks with no chart note are
///     <c>find_stem_gaps</c>'s job. Reads stems on disk only, never separates, changes nothing.
/// </summary>
internal sealed class McpStemNoteCheckTool(IUiDispatcher ui, IMcpOpenChart chart, StemPitchTrackStore tracks)
{
    /// <summary>The most note rows one call returns; the counts always cover the whole range.</summary>
    public const int MaxRows = 400;

    public async Task<object> ReadAsync(StemNoteCheckArgs args, CancellationToken cancellationToken = default)
    {
        var options = new StemNoteCheckOptions(args.DelayMs ?? StemNoteCheckOptions.Default.DelayMs, args.PresentDb ?? StemNoteCheckOptions.Default.PresentDb);
        if (options.DelayMs is < 0 or > 500) throw new McpToolException("delayMs must be 0 to 500");
        if (options.PresentDb is < -60 or > -1) throw new McpToolException("presentDb must be -60 to -1");
        var tolerance = args.PluckToleranceMs ?? StemPlucks.DefaultToleranceMs;
        if (tolerance is < 5 or > 500) throw new McpToolException("pluckToleranceMs must be 5 to 500");
        var threshold = args.OffsetThresholdMs ?? StemTimingCheck.DefaultThresholdMs;
        if (threshold is < 1 or > 500) throw new McpToolException("offsetThresholdMs must be 1 to 500");

        var (scope, notes, range, stems, projectPath, audioFile, sections) = await ui.InvokeAsync(() =>
        {
            var s = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, args.Level);
            var r = s.Range(args.FromMeasure, args.ToMeasure, args.FromMs, args.ToMs);
            return (s, StruckNotes(s), r, McpStemSource.Declared(s.Project), chart.ProjectPath, chart.AudioFile, Sections(s));
        });

        return await Task.Run(() =>
        {
            var (source, stem) = McpStemSource.Load(tracks, args.Stem, stems, projectPath, audioFile, cancellationToken);
            return Answer(scope, source, stem, notes, range, options, args.All == true, tolerance, threshold, sections);
        }, cancellationToken);
    }

    /// <summary>
    ///     The struck notes, in time order: single notes and chord notes with a pitch (no fret-hand mutes, no harmonics)
    ///     that are not the tied end of a linked note. Each carries the other notes struck with it, where its sustain ends
    ///     and whether it is played legato (a hammer-on, pull-off or tap, or the target of an unlinked slide).
    /// </summary>
    public static List<StruckNote> StruckNotes(McpChartScope scope)
    {
        var all = new List<LevelSound>();
        foreach (var n in scope.Level.Notes)
        {
            all.Add(new LevelSound(n.Position, n.Position + n.Sustain, n.StringIndex, n.Fret, n.LinkNext, n.Mute != MuteType.Full && n.Harmonic == HarmonicType.None,
                n.Hopo != HopoType.None, n.SlideTo is not null));
        }

        foreach (var c in scope.Level.Chords)
        {
            foreach (var n in c.ChordNotes)
            {
                all.Add(new LevelSound(c.Position, c.Position + n.Sustain, n.StringIndex, n.Fret, n.LinkNext, n.Mute != MuteType.Full && n.Harmonic == HarmonicType.None,
                    n.Hopo != HopoType.None, n.SlideTo is not null));
            }
        }

        all.Sort((a, b) => a.Position.CompareTo(b.Position) is var p and not 0 ? p : a.String.CompareTo(b.String));
        var tied = new HashSet<int>();
        var slidInto = new HashSet<int>();
        var lastOnString = new Dictionary<int, int>();
        for (var i = 0; i < all.Count; i++)
        {
            if (lastOnString.TryGetValue(all[i].String, out var before))
            {
                if (all[before].LinkNext) tied.Add(i);
                else if (all[before].Slides) slidInto.Add(i);
            }

            lastOnString[all[i].String] = i;
        }

        var struck = new List<(LevelSound Sound, int Midi, bool Legato)>();
        for (var i = 0; i < all.Count; i++)
        {
            var n = all[i];
            if (!n.Pitched || tied.Contains(i)) continue;
            if (SoundingPitch.SoundingMidiFor(scope.Arrangement, n.String, n.Fret) is { } midi) struck.Add((n, midi, n.Hopo || slidInto.Contains(i)));
        }

        return [.. struck.Select(n => new StruckNote(scope.Pos(n.Sound.Position), n.Sound.String, n.Sound.Fret, n.Midi,
            [.. struck.Where(o => o.Sound.Position == n.Sound.Position && o.Sound.String != n.Sound.String).Select(o => o.Midi)],
            Math.Max(scope.Grid.Ms(n.Sound.Position), scope.Grid.Ms(n.Sound.End)), n.Legato, n.Sound.LinkNext || n.Sound.Slides))];
    }

    /// <summary>The arrangement's sections in time order: where each starts (ms) and its name.</summary>
    private static List<(double Ms, string At, string Name)> Sections(McpChartScope scope) =>
    [
        .. scope.Arrangement.EventPoints.Where(e => e.Section.Length > 0).OrderBy(e => e.Position)
            .Select(e => (scope.Grid.Ms(e.Position), scope.Grid.Spell(e.Position), e.Section))
    ];

    private static object Answer(McpChartScope scope, AudioFeatureSource source, StemAnalysis stem, List<StruckNote> notes, McpRange range,
        StemNoteCheckOptions options, bool all, double tolerance, double threshold, List<(double Ms, string At, string Name)> sections)
    {
        var inRange = notes.Where(n => range.Contains(n.At.Ms)).ToList();
        var plucks = inRange.Count == 0 ? [] : stem.Plucks(inRange[0].At.Ms - tolerance, inRange[^1].At.Ms + tolerance);
        var checkedNotes = inRange.Select(n => (Note: n, Reading: StemNoteCheck.Check(stem.Pitch, n.At.Ms, n.Midi, n.Others, options),
            Pluck: StemPlucks.Nearest(plucks, n.At.Ms, tolerance))).ToList();
        var matched = checkedNotes.Where(r => r.Pluck is not null).Select(r => (r.Note.At.Ms, r.Pluck!.Value.TimeMs - r.Note.At.Ms)).ToList();
        var timing = StemTimingCheck.Classify([.. matched.Select(m => new StemTimedNote(m.Ms, scope.Grid.MeasureAtMs(m.Ms), m.Item2))], threshold);
        var kinds = new Queue<StemTimingKind>(timing.Kinds);
        var readings = checkedNotes.Select(r => (r.Note, r.Reading, r.Pluck, Timing: r.Pluck is null ? (StemTimingKind?)null : kinds.Dequeue())).ToList();
        var shown = readings.Where(r => all || r.Reading.Verdict != StemNoteVerdict.Ok || r.Pluck is null || r.Timing != StemTimingKind.Ok).ToList();
        var counts = Enum.GetValues<StemNoteVerdict>().ToDictionary(v => Name(v), v => readings.Count(r => r.Reading.Verdict == v));
        counts["noPluck"] = readings.Count - matched.Count;
        counts["offNote"] = readings.Count(r => r.Timing == StemTimingKind.Note);
        counts["offBar"] = readings.Count(r => r.Timing == StemTimingKind.Bar);
        return new
        {
            arrangement = scope.ArrangementIndex,
            arrangementName = scope.Arrangement.Name,
            level = scope.LevelIndex,
            revision = scope.Revision,
            stem = source.Name,
            delayMs = options.DelayMs,
            windowMs = Math.Round(stem.Pitch.WindowMsActual, 1),
            presentDb = options.PresentDb,
            pluckToleranceMs = tolerance,
            offsetThresholdMs = threshold,
            levelsMeaning = "dB under the strongest peak of the window read after the attack (0 = the peak); pluckOffsetMs is pluck minus note, null for no pluck",
            @checked = readings.Count,
            counts,
            drift = StemPlucks.Drift(matched).Select(d => new { fromMs = d.FromMs, toMs = d.ToMs, plucks = d.Plucks, medianOffsetMs = Math.Round(d.MedianOffsetMs, 1) }).ToList(),
            offBars = timing.Measures.Select(m => new { measure = m.Measure, plucks = m.Notes, medianOffsetMs = Math.Round(m.MedianOffsetMs, 1) }).ToList(),
            sections = SectionTiming(sections, matched, threshold),
            notes = shown.Take(MaxRows).Select(r => Row(r.Note, r.Reading, r.Pluck, r.Timing)).ToList(),
            truncated = shown.Count > MaxRows ? shown.Count - MaxRows : (int?)null
        };
    }

    // Early and late plucks per section (notes before the first section count under a null name).
    private static List<object> SectionTiming(List<(double Ms, string At, string Name)> sections, List<(double Ms, double Offset)> matched, double threshold) =>
    [
        .. matched.GroupBy(m => sections.FindLastIndex(s => s.Ms <= m.Ms)).OrderBy(g => g.Key).Select(g =>
        {
            var summary = StemTimingCheck.Summarize([.. g.Select(m => m.Offset)], threshold);
            return (object)new
            {
                section = g.Key < 0 ? null : sections[g.Key].Name,
                at = g.Key < 0 ? null : sections[g.Key].At,
                plucks = summary.Plucks,
                early = summary.Early,
                late = summary.Late,
                medianOffsetMs = Math.Round(summary.MedianOffsetMs, 1)
            };
        })
    ];

    private static object Row(StruckNote note, StemNoteReading reading, AudioOnset? pluck, StemTimingKind? timing) => new
    {
        at = note.At.At,
        ms = Math.Round(note.At.Ms, 1),
        @string = note.String,
        fret = note.Fret,
        note = McpAudioSource.NoteName(note.Midi),
        verdict = Name(reading.Verdict),
        heard = reading.HeardMidi is { } h ? McpAudioSource.NoteName(h) : null,
        heardMidi = reading.HeardMidi,
        midi = note.Midi,
        ownDb = Db(reading.OwnDb),
        octaveUpDb = Db(reading.OctaveUpDb),
        octaveDownDb = Db(reading.OctaveDownDb),
        pluckOffsetMs = pluck is { } p ? Math.Round(p.TimeMs - note.At.Ms, 1) : (double?)null,
        timing = timing?.ToString().ToLowerInvariant()
    };

    private static double? Db(double? value) => value is { } v ? Math.Round(v, 1) : null;

    private static string Name(StemNoteVerdict verdict) => verdict.ToString().ToLowerInvariant();
}

/// <summary>
///     One struck chart note: where, string and fret, its sounding pitch, the pitches struck with it, where its sustain
///     ends (ms), whether it is played legato and whether a link or a slide sets its sustain rather than how long it rings.
/// </summary>
internal sealed record StruckNote(McpPosition At, int String, int Fret, int Midi, IReadOnlyList<int> Others, double EndMs, bool Legato, bool SustainFixed = false);

/// <summary>One note or chord note as read off the level, before tied ends and unpitched notes are dropped.</summary>
internal sealed record LevelSound(FractionalPosition Position, FractionalPosition End, int String, int Fret, bool LinkNext, bool Pitched, bool Hopo, bool Slides);
