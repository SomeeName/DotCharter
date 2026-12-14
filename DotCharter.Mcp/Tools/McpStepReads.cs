using DotCharter.Core.Linking;
using DotCharter.Services.Editing.Catalog;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;
using DotCharter.Services.Export.Validation;
using DotCharter.Services.Infrastructure.Configuration;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     What a step's planner may use besides its own fields: the chart's grid, the open chart, the app's settings and
///     the services some steps run on.
/// </summary>
internal sealed record McpStepContext(
    McpGrid Grid,
    IMcpOpenChart Chart,
    Func<AppConfig> Config,
    Func<MeasureContentOptions> LinkRule,
    ChartQualityReporter Findings,
    IPhraseCatalogService? Riffs,
    McpTempoTools Tempo,
    IProjectMediaCommands? Media);

/// <summary>
///     The field reads the step planners share: positions in the grid spelling, measure spans, beats, and the
///     refusals a missing or doubled field gets. Every refusal here is a tool error the step's number is put on.
/// </summary>
internal static class McpStepReads
{
    internal static T Need<T>(T? value, string field) where T : class =>
        value ?? throw new McpToolException($"the step needs {field}");

    internal static T Need<T>(T? value, string field) where T : struct =>
        value ?? throw new McpToolException($"the step needs {field}");

    internal static ChartArrangementTarget Target(ArrangementRef a) => new(a.Arrangement, a.ArrangementName);

    internal static FractionalPosition Position(McpGrid grid, string text) => grid.TryParse(text, out var position)
        ? position
        : throw new McpToolException($"\"{text}\" is not a position on this chart's grid (measure.beat or measure.beat+n/d)");

    // A position quoted in the grid spelling; off the beat map it is a tool error, as in the other steps.
    internal static FractionalPosition GridAt(McpGrid grid, string? text, string field) =>
        grid.TryParse(Need(text, field), out var position)
            ? position
            : throw new McpToolException($"\"{text}\" is not a position on this chart's grid (measure.beat)");

    internal static FractionalPosition? Maybe(McpGrid grid, string? at) => at is null ? null : Pos(grid, at);

    internal static FractionalPosition Pos(McpGrid grid, string at) => grid.TryParse(at, out var position)
        ? position
        : throw new McpToolException($"\"{at}\" is not a position on this chart's grid (measure.beat or measure.beat+n/d)");

    // A note edit's positions are grid spellings, read exactly as the other proposal kinds read theirs.
    internal static NoteEdit Edit(McpGrid grid, NoteEditArg e) => new(e.Kind, Pos(grid, e.At), e.String, e.Fret,
        Maybe(grid, e.EndAt), e.Techniques, Maybe(grid, e.NewAt), e.NewString, e.NewFret, Maybe(grid, e.Through), Maybe(grid, e.PasteAt),
        e.TemplateId, e.Chord);

    internal static VocalTrackTarget Vocals(VocalTrackRef? given)
    {
        var vocals = Need(given, "vocals");
        return new VocalTrackTarget(vocals.VocalTrack, vocals.VocalTrackName);
    }

    internal static LyricSyllable Syllable(McpGrid grid, LyricSyllableArg s) =>
        new(Pos(grid, s.At), Pos(grid, s.End), s.Text ?? throw new McpToolException("a syllable needs text"), s.Note);

    // Measures fromMeasure to toMeasure (1-based, inclusive) on one level (the hardest when none) become beats.
    internal static ChordStepSpan Span(McpGrid grid, ArrangementRef? arrangement, int? level, int? fromMeasure, int? toMeasure)
    {
        var from = Need(fromMeasure, "fromMeasure");
        var to = Need(toMeasure, "toMeasure");
        if (from < 1 || to < from || to > grid.MeasureCount)
            throw new McpToolException($"measures {from} to {to} are not on the grid (1 to {grid.MeasureCount})");
        return new ChordStepSpan(Target(Need(arrangement, "arrangement")), level,
            new FractionalPosition(grid.MeasureStartBeat(from)), new FractionalPosition(grid.MeasureEndBeat(to)));
    }

    // Measures fromMeasure to toMeasure, or the one position at (a span that ends where it starts), never both.
    internal static ChordStepSpan SpanOrAt(McpGrid grid, ArrangementRef? arrangement, int? level, int? fromMeasure, int? toMeasure, string? at)
    {
        if (at is null) return Span(grid, arrangement, level, fromMeasure, toMeasure);
        if (fromMeasure is not null || toMeasure is not null)
            throw new McpToolException("the step needs fromMeasure and toMeasure, or at, not both");
        var position = Position(grid, at);
        return new ChordStepSpan(Target(Need(arrangement, "arrangement")), level, position, position);
    }

    // A split's uses: measures fromMeasure to toMeasure, the one position at, or the listed positions, only one of them.
    internal static SplitChordTemplateStep SplitTemplate(McpGrid grid, SplitChordTemplateStepArg step)
    {
        if (step.Positions is not { Length: > 0 } listed)
        {
            return new SplitChordTemplateStep(SpanOrAt(grid, step.Arrangement, step.Level, step.FromMeasure, step.ToMeasure, step.At),
                McpTemplateRefs.Id(step.TemplateId, step.TemplateFrets, "templateId"), null);
        }

        if (step.At is not null || step.FromMeasure is not null || step.ToMeasure is not null)
            throw new McpToolException("the step needs fromMeasure and toMeasure, at, or positions, only one of them");
        List<FractionalPosition> positions = [.. listed.Select(p => Position(grid, p))];
        return new SplitChordTemplateStep(new ChordStepSpan(Target(Need(step.Arrangement, "arrangement")), step.Level, positions.Min(), positions.Max()),
            McpTemplateRefs.Id(step.TemplateId, step.TemplateFrets, "templateId"), positions);
    }

    // Every finding of the code; fromMeasure and toMeasure come together or not at all.
    internal static FixAllStep FixAll(McpStepContext c, FixAllStepArg step)
    {
        var arrangement = Target(Need(step.Arrangement, "arrangement"));
        var code = Need(step.Code, "code");
        var byMeasure = step.FromMeasure is not null || step.ToMeasure is not null;
        var byGrid = step.Start is not null || step.End is not null;
        var byMs = step.FromMs is not null || step.ToMs is not null;
        if ((byMeasure ? 1 : 0) + (byGrid ? 1 : 0) + (byMs ? 1 : 0) > 1)
            throw new McpToolException("give fixAll's range one way: fromMeasure and toMeasure, start and end (measure.beat), or fromMs and toMs");
        if (byMeasure)
        {
            var span = Span(c.Grid, step.Arrangement, null, step.FromMeasure, step.ToMeasure);
            return new FixAllStep(arrangement, code, span.Start, span.End, c.Findings);
        }

        return byGrid
            ? new FixAllStep(arrangement, code, step.Start is { } start ? Position(c.Grid, start) : null, step.End is { } end ? Position(c.Grid, end) : null,
                c.Findings)
            : new FixAllStep(arrangement, code, c.Grid.PositionAtMs(step.FromMs), c.Grid.PositionAtMs(step.ToMs), c.Findings);
    }

    // Tone changes named by index (changes, from get_tone_changes) or by position (positions), never both.
    internal static List<ToneChangePick> Picks(McpGrid grid, int[]? changes, string[]? positions) => (changes, positions) switch
    {
        ({ Length: > 0 } indexes, null) => [.. indexes.Select(i => new ToneChangePick(i, null))],
        (null, { Length: > 0 } spots) => [.. spots.Select(p => new ToneChangePick(null, Position(grid, p)))],
        _ => throw new McpToolException("the step needs changes (indexes from get_tone_changes) or positions, not both")
    };

    // A place is a grid position (at) or a time (ms), never both.
    internal static ToneChangePlace Place(McpGrid grid, string? at, double? ms) => (at, ms) switch
    {
        ({ } spot, null) => new ToneChangePlace(Position(grid, spot), null),
        (null, { } time) => new ToneChangePlace(null, time),
        _ => throw new McpToolException("the step needs at (measure.beat) or ms, not both")
    };

    // A time is a grid position (at) or milliseconds (ms), never both.
    internal static double Ms(McpGrid grid, string? at, double? ms) => (at, ms) switch
    {
        ({ } spot, null) => grid.Ms(Position(grid, spot)),
        (null, { } time) => time,
        _ => throw new McpToolException("the step needs at (measure.beat) or ms, not both")
    };

    internal static int WholeMs(double ms) => ms == Math.Round(ms) && Math.Abs(ms) <= int.MaxValue
        ? (int)ms
        : throw new McpToolException($"ms {ms} is not a whole number of milliseconds");

    // Measures fromMeasure to toMeasure (1-based, inclusive) of the whole song become the beats they start and end on.
    internal static FractionalPosition MeasureStart(McpGrid grid, int? fromMeasure, int? toMeasure) =>
        new(grid.MeasureStartBeat(Measures(grid, fromMeasure, toMeasure).From));

    internal static FractionalPosition MeasureEnd(McpGrid grid, int? fromMeasure, int? toMeasure) =>
        new(grid.MeasureEndBeat(Measures(grid, fromMeasure, toMeasure).To));

    private static (int From, int To) Measures(McpGrid grid, int? fromMeasure, int? toMeasure)
    {
        var from = Need(fromMeasure, "fromMeasure");
        var to = Need(toMeasure, "toMeasure");
        return from < 1 || to < from || to > grid.MeasureCount
            ? throw new McpToolException($"measures {from} to {to} are not on the grid (1 to {grid.MeasureCount})")
            : (from, to);
    }

    // A "measure.beat" that names a beat itself, not a spot between two.
    internal static int OnBeat(McpGrid grid, string text)
    {
        var position = Position(grid, text);
        return position.Fraction.DoubleValue == 0 ? position.BeatId : throw new McpToolException($"\"{text}\" is between two beats; name a beat");
    }

    // Beat beat (1-based) of measure measure, as get_beats lists them, becomes the beat's index in the grid.
    internal static int BeatIndex(McpGrid grid, int? measureGiven, int? beatGiven)
    {
        var measure = Need(measureGiven, "measure");
        var beat = Need(beatGiven, "beat");
        if (measure < 1 || measure > grid.MeasureCount)
            throw new McpToolException($"measure {measure} is not on the grid (1 to {grid.MeasureCount})");
        var start = grid.MeasureStartBeat(measure);
        var beats = grid.MeasureEndBeat(measure) - start;
        return beat >= 1 && beat <= beats ? start + beat - 1 : throw new McpToolException($"measure {measure} has beats 1 to {beats}");
    }

    internal static FixChartGroups Groups(FixChartGroupArg groups) => groups switch
    {
        FixChartGroupArg.Errors => FixChartGroups.Errors,
        FixChartGroupArg.Polish => FixChartGroups.Polish,
        _ => FixChartGroups.Both
    };

    internal static ExportFixKind Fix(ExportFixArg fix) => fix switch
    {
        ExportFixArg.AutoFix => ExportFixKind.AutoFix,
        ExportFixArg.FillFhp => ExportFixKind.FillFhp,
        _ => ExportFixKind.GenerateStructure
    };

    internal static LinkGroupTarget Group(string? groupId, string? group) => new(Need(groupId, "groupId"), Need(group, "group"));

    // Measure numbers as the tools spell them (1-based, inclusive) become beats; the link rules check whole measures.
    internal static List<LinkRunTarget> Runs(McpGrid grid, LinkRunArg[]? runs) =>
    [
        .. Need(runs, "runs").Select(r => r.FromMeasure < 1 || r.ToMeasure < r.FromMeasure || r.ToMeasure > grid.MeasureCount
            ? throw new McpToolException($"measures {r.FromMeasure} to {r.ToMeasure} are not on the grid (1 to {grid.MeasureCount})")
            : new LinkRunTarget(new ChartArrangementTarget(r.Arrangement, r.ArrangementName),
                new FractionalPosition(grid.MeasureStartBeat(r.FromMeasure)), new FractionalPosition(grid.MeasureEndBeat(r.ToMeasure))))
    ];

    internal static ArrangementSettingsChange ArrangementSettings(string? name, ArrangementTypeArg? type, ArrangementSubtypeArg? subtype, int? capo,
        double? centOffset, int[]? tuning) => new(name, type is { } t ? (ArrangementType)t : null, subtype is { } s ? (ArrangementSubtype)s : null,
        capo, centOffset, tuning);
}
