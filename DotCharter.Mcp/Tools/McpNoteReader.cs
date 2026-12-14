using System.Text.Json;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The <c>get_notes</c> read: every note and chord in a range on one level with ALL its fields, so a client can see
///     what a <c>notes</c> step would change before it proposes one. Positions and sustain ends are grid spellings a
///     note edit quotes back; a field at its default is left out. With <c>compact</c> each row is only the position,
///     string and fret (a chord: its template and [string, fret] pairs) plus, under <c>t</c>, only the fields that are set,
///     so a whole song fits in a client's context; <c>techniques: false</c> leaves <c>t</c> out as well.
/// </summary>
internal static class McpNoteReader
{
    public static object Notes(IMcpOpenChart chart, NotesArgs args)
    {
        if (args.Techniques is not null && !args.Compact)
            throw new McpToolException("techniques only goes with compact; the full read already has every field");
        var techniques = args.Techniques ?? true;
        var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, args.Level);
        var inRange = scope.Range(args.FromMeasure, args.ToMeasure, args.FromMs, args.ToMs);
        var rows = scope.Level.Notes.Where(n => inRange.Contains(n.Position))
            .Select(n => (n.Position, n.StringIndex, Row: args.Compact ? CompactNote(scope, n, techniques) : Note(scope, n)))
            .Concat(scope.Level.Chords.Where(c => inRange.Contains(c.Position))
                .Select(c => (c.Position, StringIndex: -1, Row: args.Compact ? CompactChord(scope, c, techniques) : Chord(scope, c))))
            .OrderBy(r => r.Position).ThenBy(r => r.StringIndex)
            .Select(r => r.Row)
            .ToList();
        return McpChartReader.Paged(scope, "notes", rows, args.Cursor, McpPaging.MaxSounds);
    }

    private static object Note(McpChartScope scope, GuitarNote n) => new
    {
        type = "note",
        position = scope.Pos(n.Position),
        fields = Fields(scope, n.Position, n),
        ignore = n.Ignore ? true : (bool?)null,
        leftHandFinger = n.LeftHandFinger >= 0 ? n.LeftHandFinger : (int?)null,
        pickDirection = n.PickDirection == PickDirectionType.None ? null : Json(n.PickDirection)
    };

    private static object Chord(McpChartScope scope, Chord c) => new
    {
        type = "chord",
        position = scope.Pos(c.Position),
        templateId = c.TemplateId,
        ignore = c.Ignore ? true : (bool?)null,
        splitIntoNotes = c.SplitIntoNotes ? true : (bool?)null,
        forceNoNotes = c.ForceNoNotes ? true : (bool?)null,
        notes = c.ChordNotes.OrderBy(n => n.StringIndex).Select(n => new { fields = Fields(scope, c.Position, n), ignore = n.Ignore ? true : (bool?)null })
    };

    private static object CompactNote(McpChartScope scope, GuitarNote n, bool techniques) => new
    {
        at = scope.Grid.Spell(n.Position),
        s = n.StringIndex,
        f = n.Fret,
        t = techniques ? Set(scope, n.Position, n, n.Ignore,
            ("leftHandFinger", n.LeftHandFinger >= 0 ? n.LeftHandFinger : null),
            ("pickDirection", n.PickDirection == PickDirectionType.None ? null : Json(n.PickDirection))) : null
    };

    private static object CompactChord(McpChartScope scope, Chord c, bool techniques) => new
    {
        at = scope.Grid.Spell(c.Position),
        c = c.TemplateId,
        n = c.ChordNotes.OrderBy(n => n.StringIndex).Select(n => CompactPair(scope, c.Position, n, techniques)).ToList(),
        t = techniques ? Flags(("ignore", c.Ignore), ("staccato", c.Staccato), ("splitIntoNotes", c.SplitIntoNotes), ("forceNoNotes", c.ForceNoNotes)) : null
    };

    /// <summary>A chord note as [string, fret], or [string, fret, techniques] when it has some and they were asked for.</summary>
    private static object[] CompactPair(McpChartScope scope, FractionalPosition at, ChordNote n, bool techniques) =>
        (techniques ? Set(scope, at, n, n.Ignore) : null) is { } set ? [n.StringIndex, n.Fret, set] : [n.StringIndex, n.Fret];

    /// <summary>The techniques set on a sound, named as the full read names them; null when none is.</summary>
    private static Dictionary<string, object>? Set(McpChartScope scope, FractionalPosition at, IGuitarSound n, bool ignore,
        params (string Name, object? Value)[] extra)
    {
        var set = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var field in JsonSerializer.SerializeToElement(Fields(scope, at, n), McpJson.Options).EnumerateObject())
        {
            if (field.Name is not ("string" or "fret" or "sustainMs")) set[field.Name] = field.Value;
        }

        if (ignore) set["ignore"] = true;
        foreach (var (name, value) in extra)
        {
            if (value is not null) set[name] = value;
        }

        return set.Count == 0 ? null : set;
    }

    private static Dictionary<string, object>? Flags(params (string Name, bool On)[] flags)
    {
        var set = flags.Where(f => f.On).ToDictionary(f => f.Name, _ => (object)true);
        return set.Count == 0 ? null : set;
    }

    private static object Fields(McpChartScope scope, FractionalPosition at, IGuitarSound n) => new
    {
        @string = n.StringIndex,
        fret = n.Fret,
        endAt = n.Sustain > FractionalPosition.Zero ? scope.Grid.Spell(at + n.Sustain) : null,
        sustainMs = n.Sustain > FractionalPosition.Zero ? Math.Round(scope.Grid.Ms(at + n.Sustain) - scope.Grid.Ms(at), 1) : (double?)null,
        mute = n.Mute == MuteType.None ? null : Json(n.Mute),
        hopo = n.Hopo == HopoType.None ? null : Json(n.Hopo),
        harmonic = n.Harmonic == HarmonicType.None ? null : Json(n.Harmonic),
        bassPicking = n.BassPicking == BassPickingType.None ? null : Json(n.BassPicking),
        vibrato = n.Vibrato ? true : (bool?)null,
        tremolo = n.Tremolo ? true : (bool?)null,
        accent = n.Accent ? true : (bool?)null,
        staccato = n.Staccato ? true : (bool?)null,
        pickScrape = n.PickScrape ? true : (bool?)null,
        slideIn = n.SlideIn == SlideInDirection.None ? null : Json(n.SlideIn),
        slideInFret = n.SlideIn == SlideInDirection.None ? null : n.SlideInFret,
        leftHandTap = n.LeftHandTap ? true : (bool?)null,
        linkNext = n.LinkNext ? true : (bool?)null,
        slideTo = n.UnpitchedSlide ? null : n.SlideTo,
        unpitchedSlideTo = n.UnpitchedSlide ? n.SlideTo : null,
        bend = n.BendValues.Count == 0 ? null : n.BendValues.Select(b => new { at = scope.Grid.Spell(b.Position), step = b.Step }).ToList()
    };

    private static string Json<T>(T value) where T : struct, Enum
    {
        var name = value.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }
}

/// <summary>
///     The <c>get_notes</c> range (as <see cref="RangeArgs" />), plus <c>compact</c>: position, string and fret only, and
///     <c>techniques</c>: with compact, whether the set fields come too (left out: they do).
/// </summary>
internal sealed record NotesArgs(
    int Arrangement,
    string ArrangementName,
    int? FromMeasure = null,
    int? ToMeasure = null,
    double? FromMs = null,
    double? ToMs = null,
    int? Level = null,
    string? Cursor = null,
    bool Compact = false,
    bool? Techniques = null);
