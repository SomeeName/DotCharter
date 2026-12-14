using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Export.DynamicDifficulty;
using DotCharter.Services.Parsing.Xml.Song;

namespace DotCharter.Services.Export.Preview;

/// <summary>
///     The export preview: what a Rocksmith export would drop, change or refuse, with the spot of each,
///     before any file is written. It is a DRY RUN, not a list of rules: each arrangement goes through the export's
///     own preparation (<see cref="RocksmithPackageBuilder.PrepareArrangement" />: the refusal, the generated
///     phrases, DLC Builder's fixes and levels, the low bass fix) on a copy, then through the RS XML writer and
///     reader, and the result is compared with the chart. A change the export starts making shows up here without
///     anyone adding it to a list.
///     <para>
///         Notes, techniques and anchors are compared on the hardest level, the one the charter wrote; generated
///         levels are reported once, as a count. A technique is any flag, kind or fret field on a note or chord
///         (read by reflection, so a new technique field is compared too) that differs at the same string and
///         millisecond. Times are whole milliseconds, as the package writes them, so the rounding to a millisecond
///         itself is not a change.
///     </para>
/// </summary>
public static class RocksmithExportPreview
{
    /// <summary>The note fields that are a place or a length, not a technique, or are not part of a package.</summary>
    private static readonly HashSet<string> NotTechniques = new(StringComparer.Ordinal)
    {
        nameof(GuitarNote.Position), nameof(GuitarNote.Sustain), nameof(GuitarNote.StringIndex), nameof(GuitarNote.Fret),
        nameof(GuitarNote.NotationDuration), nameof(GuitarNote.BendValues), nameof(GuitarNote.SlideInFret),
        nameof(GuitarNote.VibratoStrength), nameof(GuitarNote.LeftHandFinger), nameof(Chord.IgnoreDerived),
        nameof(Chord.TemplateId), nameof(Chord.ChordNotes), nameof(ChordNote.ExplicitSustain)
    };

    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> TechniqueFields = new();

    /// <summary>The build options the export dialog and a save use for these settings, with no paths (nothing is written).</summary>
    public static RocksmithBuildOptions OptionsFor(AppConfig config, double songLengthMs, bool fixLowBassTuning,
        IReadOnlyCollection<string>? arrangements = null) => new()
        {
            OutputPath = "",
            AudioPath = "",
            SongLengthMs = songLengthMs,
            FixLowBassTuning = fixLowBassTuning,
            ArrangementFilter = arrangements?.ToList(),
            DlcBuilderSteps = DlcBuilderSteps.FromConfig(config),
            ChordNameOptions = NewChordNames.OptionsFor(config)
        };

    /// <summary>
    ///     Every change the export would make to <paramref name="project" />'s instrumental arrangements (those
    ///     <see cref="RocksmithBuildOptions.ArrangementFilter" /> keeps), in arrangement order, then by time. The
    ///     project is not changed: the run works on a copy. Without a logger the export's log lines are dropped.
    /// </summary>
    public static IReadOnlyList<ExportChange> Build(ChartProject project, RocksmithBuildOptions options, IAppLogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(options);
        logger ??= new SilentLog();
        if (project.Beats.Count < 2) return [];
        var changes = new List<ExportChange>();
        foreach (var chart in project.Arrangements.Where(a => a.ArrangementType != ArrangementType.Vocal)
                     .Where(a => options.ArrangementFilter == null || options.ArrangementFilter.Contains(a.Name)))
        {
            changes.AddRange(ForArrangement(project, chart, options, logger));
        }

        return changes;
    }

    private static List<ExportChange> ForArrangement(ChartProject project, Arrangement chart, RocksmithBuildOptions options, IAppLogger logger)
    {
        var name = chart.Name;
        var copy = ChartProjectCloner.Clone(project, retainIdentities: true);
        var working = copy.Arrangements[project.Arrangements.IndexOf(chart)];
        var warnings = new List<string>();
        Arrangement prepared;
        try
        {
            prepared = RocksmithPackageBuilder.PrepareArrangement(copy, working, options, options.SongLengthMs, logger, warnings);
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException)
        {
            return [new ExportChange(ExportChangeKind.Refused, name, Subject: ex.Message)];
        }

        var changes = warnings.Select(w => new ExportChange(ExportChangeKind.Warning, name, Subject: w)).ToList();
        var shipped = RoundTrip(copy, prepared, options);
        var spot = new Spot(project.Beats, shipped.Beats);

        if (prepared.CentOffset != chart.CentOffset)
        {
            changes.Add(new ExportChange(ExportChangeKind.TuningShifted, name,
                Before: Cents(chart.CentOffset), After: Cents(prepared.CentOffset)));
        }

        var exported = shipped.Arrangements[0];
        if (exported.Levels.Count != chart.Levels.Count && chart.Levels.Count > 0)
        {
            changes.Add(new ExportChange(ExportChangeKind.LevelsGenerated, name,
                Before: Count(chart.Levels.Count), After: Count(exported.Levels.Count)));
        }

        Phrases(changes, name, chart, exported, spot);
        Sections(changes, name, chart, exported, spot);
        if (Hardest(chart) is { } before && Hardest(exported) is { } after)
        {
            Anchors(changes, name, before, after, exported, spot);
            Sounds(changes, name, before, after, spot);
        }

        return [.. changes.OrderBy(c => c.TimeMs ?? double.MinValue)];
    }

    /// <summary>The arrangement as the package's RS XML carries it: written and read back, as DLC Builder's steps do.</summary>
    private static ChartProject RoundTrip(ChartProject project, Arrangement arrangement, RocksmithBuildOptions options)
    {
        var single = new ChartProject
        {
            AudioFileName = project.AudioFileName,
            Bpm = project.Bpm,
            Chart = project.Chart,
            Beats = project.Beats,
            Arrangements = [arrangement],
        };
        var writer = new RsXmlSongWriter
        {
            ChordNameOptions = options.ChordNameOptions,
            SlideInFretDistance = options.DlcBuilderSteps?.SlideInFretDistance ?? options.SlideInFretDistance
        };
        var document = writer.Write(single, options.SongLengthMs > 0 ? options.SongLengthMs : null);
        return new RsXmlSongReader().ReadDocument(document, "export-preview.xml");
    }

    private static ChartLevel? Hardest(Arrangement arrangement) => arrangement.Levels.MaxBy(l => l.DifficultyIndex);

    private static void Phrases(List<ExportChange> changes, string name, Arrangement chart, Arrangement exported, Spot spot)
    {
        var before = PhraseStarts(chart, spot.ChartMs);
        var after = PhraseStarts(exported, spot.ShippedMs);
        if (before.Count == 0)
        {
            if (after.Count > 0) changes.Add(new ExportChange(ExportChangeKind.PhrasesGenerated, name, After: Count(after.Count)));
            return;
        }

        foreach (var (ms, phrase) in before)
        {
            if (!after.TryGetValue(ms, out var shipped))
                changes.Add(spot.At(ExportChangeKind.PhraseRemoved, name, ms) with { Subject = phrase });
            else if (!string.Equals(shipped, phrase, StringComparison.Ordinal))
                changes.Add(spot.At(ExportChangeKind.PhraseRenamed, name, ms) with { Before = phrase, After = shipped });
        }

        foreach (var (ms, phrase) in after.Where(p => !before.ContainsKey(p.Key)))
            changes.Add(spot.At(ExportChangeKind.PhraseAdded, name, ms) with { Subject = phrase });
    }

    /// <summary>Each phrase start's name, by whole millisecond: the iterations, and the phrase markers on event points the writers merge in.</summary>
    private static Dictionary<long, string> PhraseStarts(Arrangement arrangement, Func<FractionalPosition, long> ms)
    {
        var starts = new Dictionary<long, string>();
        foreach (var iteration in arrangement.PhraseIterations)
        {
            if (iteration.PhraseId >= 0 && iteration.PhraseId < arrangement.Phrases.Count)
                starts.TryAdd(ms(iteration.Position), arrangement.Phrases[iteration.PhraseId]);
        }

        foreach (var point in arrangement.EventPoints.Where(p => !string.IsNullOrEmpty(p.Phrase)))
            starts.TryAdd(ms(point.Position), point.Phrase);
        return starts;
    }

    private static void Sections(List<ExportChange> changes, string name, Arrangement chart, Arrangement exported, Spot spot)
    {
        var before = Marks(chart, p => p.Section, spot.ChartMs);
        var after = Marks(exported, p => p.Section, spot.ShippedMs);
        foreach (var (ms, section) in before)
        {
            after.TryGetValue(ms, out var shipped);
            if (!string.Equals(shipped, section, StringComparison.Ordinal))
                changes.Add(spot.At(ExportChangeKind.SectionChanged, name, ms) with { Before = section, After = shipped ?? "" });
        }

        foreach (var (ms, section) in after.Where(p => !before.ContainsKey(p.Key)))
            changes.Add(spot.At(ExportChangeKind.SectionChanged, name, ms) with { After = section });

        var eventsBefore = EventSet(chart, spot.ChartMs);
        var eventsAfter = EventSet(exported, spot.ShippedMs);
        foreach (var (ms, code) in eventsBefore.Except(eventsAfter))
            changes.Add(spot.At(ExportChangeKind.EventRemoved, name, ms) with { Subject = code });
        foreach (var (ms, code) in eventsAfter.Except(eventsBefore))
            changes.Add(spot.At(ExportChangeKind.EventAdded, name, ms) with { Subject = code });
    }

    private static Dictionary<long, string> Marks(Arrangement arrangement, Func<EventPoint, string> mark, Func<FractionalPosition, long> ms)
    {
        var marks = new Dictionary<long, string>();
        foreach (var point in arrangement.EventPoints.Where(p => !string.IsNullOrEmpty(mark(p))))
            marks.TryAdd(ms(point.Position), mark(point));
        return marks;
    }

    /// <summary>The events at each time, without the time signatures: the writers spell the beat map's own metre as
    /// <c>TS:</c> events, so they say nothing the chart does not.</summary>
    private static HashSet<(long Ms, string Code)> EventSet(Arrangement arrangement, Func<FractionalPosition, long> ms) =>
    [
        .. arrangement.EventPoints.Where(p => !string.IsNullOrWhiteSpace(p.Events))
            .SelectMany(p => p.Events.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(e => (ms(p.Position), e)))
            .Where(e => !e.Item2.StartsWith("TS:", StringComparison.OrdinalIgnoreCase))
    ];

    private static void Anchors(List<ExportChange> changes, string name, ChartLevel chart, ChartLevel exported, Arrangement shipped, Spot spot)
    {
        var before = chart.Anchors.Select(a => (Ms: spot.ChartMs(a.Position), a.Fret, a.Width)).ToHashSet();
        var after = exported.Anchors.Select(a => (Ms: spot.ShippedMs(a.Position), a.Fret, a.Width)).ToHashSet();
        var phraseStarts = PhraseStarts(shipped, spot.ShippedMs);
        foreach (var anchor in before.Except(after))
        {
            changes.Add(spot.At(ExportChangeKind.AnchorRemoved, name, anchor.Ms) with
            {
                Subject = AnchorText(anchor.Fret, anchor.Width),
                Fret = anchor.Fret
            });
        }

        foreach (var anchor in after.Except(before))
        {
            var kind = phraseStarts.ContainsKey(anchor.Ms) ? ExportChangeKind.AnchorCopiedToPhraseStart : ExportChangeKind.AnchorAdded;
            changes.Add(spot.At(kind, name, anchor.Ms) with { Subject = AnchorText(anchor.Fret, anchor.Width), Fret = anchor.Fret });
        }
    }

    private static string AnchorText(int fret, int width) => width > 0
        ? string.Create(CultureInfo.InvariantCulture, $"{fret}+{width}")
        : fret.ToString(CultureInfo.InvariantCulture);

    private sealed record Sound(long Ms, int String, int Fret, object Note, Chord? Chord);

    private static List<Sound> SoundsOf(ChartLevel level, Func<FractionalPosition, long> ms)
    {
        var sounds = level.Notes.Select(n => new Sound(ms(n.Position), n.StringIndex, n.Fret, n, null)).ToList();
        foreach (var chord in level.Chords)
        {
            var at = ms(chord.Position);
            sounds.AddRange(chord.ChordNotes.Select(cn => new Sound(at, cn.StringIndex, cn.Fret, cn, chord)));
        }

        return sounds;
    }

    private static void Sounds(List<ExportChange> changes, string name, ChartLevel chart, ChartLevel exported, Spot spot)
    {
        var after = SoundsOf(exported, spot.ShippedMs);
        var byString = after.GroupBy(s => s.String).ToDictionary(g => g.Key, g => g.ToList());
        var matched = new HashSet<Sound>(ReferenceEqualityComparer.Instance);
        var comparedChords = new HashSet<Chord>(ReferenceEqualityComparer.Instance);
        foreach (var sound in SoundsOf(chart, spot.ChartMs).OrderBy(s => s.Ms))
        {
            var candidates = byString.TryGetValue(sound.String, out var list) ? list : [];
            var same = candidates.Where(s => !matched.Contains(s) && Math.Abs(s.Ms - sound.Ms) <= 1)
                .OrderBy(s => s.Fret == sound.Fret ? 0 : 1).FirstOrDefault();
            if (same is not null)
            {
                matched.Add(same);
                Compare(changes, name, sound, same, spot);
                if (sound.Chord is { } chord && same.Chord is { } shippedChord && comparedChords.Add(chord))
                    CompareFields(changes, name, sound with { Note = chord }, shippedChord, spot);
                continue;
            }

            var moved = candidates.Where(s => !matched.Contains(s) && s.Fret == sound.Fret && Math.Abs(s.Ms - sound.Ms) <= 100)
                .OrderBy(s => Math.Abs(s.Ms - sound.Ms)).FirstOrDefault();
            if (moved is not null)
            {
                matched.Add(moved);
                changes.Add(Note(spot, ExportChangeKind.NoteMoved, name, sound) with
                {
                    After = (moved.Ms - sound.Ms).ToString("+0;-0", CultureInfo.InvariantCulture)
                });
                Compare(changes, name, sound, moved, spot);
                continue;
            }

            changes.Add(Note(spot, ExportChangeKind.NoteRemoved, name, sound));
        }

        foreach (var added in after.Where(s => !matched.Contains(s)))
            changes.Add(Note(spot, ExportChangeKind.NoteAdded, name, added));
    }

    private static void Compare(List<ExportChange> changes, string name, Sound chart, Sound shipped, Spot spot)
    {
        CompareFields(changes, name, chart, shipped.Note, spot);
        var bendsBefore = ((IGuitarSound)chart.Note).BendValues.Count;
        var bendsAfter = ((IGuitarSound)shipped.Note).BendValues.Count;
        if (bendsBefore != bendsAfter)
        {
            changes.Add(Note(spot, ExportChangeKind.TechniqueChanged, name, chart) with
            {
                Subject = "BendValues",
                Before = Count(bendsBefore),
                After = Count(bendsAfter)
            });
        }
    }

    /// <summary>Every technique field the two objects share, one change per field that differs.</summary>
    private static void CompareFields(List<ExportChange> changes, string name, Sound chart, object shipped, Spot spot)
    {
        var shippedFields = Fields(shipped.GetType()).ToDictionary(p => p.Name, StringComparer.Ordinal);
        foreach (var field in Fields(chart.Note.GetType()))
        {
            if (!shippedFields.TryGetValue(field.Name, out var other)) continue;
            var before = Text(field.GetValue(chart.Note));
            var after = Text(other.GetValue(shipped));
            if (before == after) continue;
            changes.Add(Note(spot, ExportChangeKind.TechniqueChanged, name, chart) with { Subject = field.Name, Before = before, After = after });
        }
    }

    private static PropertyInfo[] Fields(Type type) => TechniqueFields.GetOrAdd(type, static t =>
    [
        .. t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0 && !NotTechniques.Contains(p.Name))
            .Where(p => IsTechniqueType(p.PropertyType))
            .OrderBy(p => p.Name, StringComparer.Ordinal)
    ]);

    private static bool IsTechniqueType(Type type)
    {
        var inner = Nullable.GetUnderlyingType(type) ?? type;
        return inner == typeof(bool) || inner == typeof(int) || inner.IsEnum;
    }

    private static string Text(object? value) => value switch
    {
        null => "",
        bool b => b ? "on" : "off",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? ""
    };

    private static ExportChange Note(Spot spot, ExportChangeKind kind, string name, Sound sound) =>
        spot.At(kind, name, sound.Ms) with { String = sound.String + 1, Fret = sound.Fret };

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Cents(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>A logger that writes nothing, for a caller with no log of its own (an MCP read).</summary>
    private sealed class SilentLog : IAppLogger
    {
        public string CurrentLogPath => "";
        public bool IsEnabled(AppLogCategory category) => false;
        public void Flush() { }
        public void ReloadSettings() { }
        public void Trace(AppLogCategory category, string message) { }
        public void Debug(AppLogCategory category, string message) { }
        public void Info(AppLogCategory category, string message) { }
        public void Warning(AppLogCategory category, string message) { }
        public void Warning(AppLogCategory category, string message, Exception? exception) { }
        public void Error(AppLogCategory category, string message, Exception? exception = null) { }
        public void External(string source, string message) { }

        event Action<LogEmittedArgs>? IAppLogger.LogEmitted
        {
            add { }
            remove { }
        }

        public IDisposable BeginTimedOperation(AppLogCategory category, string operationName, string? details = null) => new NoOp();
        public void LogUnhandledException(string source, Exception exception) { }

        private sealed class NoOp : IDisposable
        {
            public void Dispose() { }
        }
    }

    /// <summary>Whole-millisecond times on both grids, and the measure a time falls in on the chart's.</summary>
    private sealed class Spot(IList<BeatMarker> chartBeats, IList<BeatMarker> shippedBeats)
    {
        public long ChartMs(FractionalPosition position) => (long)Math.Round(TimelineMath.CalculateTimeMs(position, chartBeats));

        public long ShippedMs(FractionalPosition position) => (long)Math.Round(TimelineMath.CalculateTimeMs(position, shippedBeats));

        public ExportChange At(ExportChangeKind kind, string arrangement, long ms) =>
            new(kind, arrangement, ms, Measure(ms));

        private int Measure(long ms)
        {
            var measure = 0;
            foreach (var beat in chartBeats)
            {
                if (beat.Time > ms + 0.5) break;
                if (beat.IsMeasure) measure++;
            }

            return Math.Max(1, measure);
        }
    }
}
