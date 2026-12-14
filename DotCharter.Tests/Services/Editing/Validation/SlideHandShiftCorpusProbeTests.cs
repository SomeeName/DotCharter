using System.Globalization;
using System.Text.Json;
using DotCharter.Services.Editing.FretAnchors;
using DotCharter.Services.Parsing.Xml;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     Local probe (#1417): counts D123, a pitched slide with no FHP shift at its end, over finished charts, on the
///     charter's own anchors and on the anchors auto FHP writes for the same notes, by slide distance; and how many the
///     fix clears without a finding of another code. It reads the <c>tools/chart-eval</c> corpus files named by
///     <c>DOTCHARTER_GRIP_CORPUS</c> and skips without them. It asserts nothing about the counts: the corpus is not in
///     the repo, and the default-gate guard is <c>SlideHandShiftRuleTests</c>.
/// </summary>
public sealed class SlideHandShiftCorpusProbeTests(ITestOutputHelper output)
{
    private const string CorpusVariable = "DOTCHARTER_GRIP_CORPUS";
    private const string Code = "D123";

    [Fact]
    public void CountTheSlidesWithNoFhpShiftOverTheCorpus()
    {
        var files = (Environment.GetEnvironmentVariable(CorpusVariable) ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(File.Exists).ToList();
        Assert.SkipWhen(files.Count == 0, $"{CorpusVariable} names no corpus file.");

        var validator = new ArrangementValidationService(new FakeAppLogger());
        var arrangements = 0;
        var firing = 0;
        var slides = 0;
        var reference = new SortedDictionary<int, int>();
        var generated = new SortedDictionary<int, int>();
        var (fixedClean, fixNone, fixDirty) = (0, 0, 0);
        var samples = new List<string>();
        foreach (var a in files.SelectMany(f => JsonDocument.Parse(File.ReadAllText(f)).RootElement.EnumerateArray())
                     .SelectMany(song => song.GetProperty("arrangements").EnumerateArray()))
        {
            ChartProject project;
            try { project = new XmlChartSerializer().Load(a.GetProperty("xml").GetString()!); }
            catch (Exception) { continue; }
            if (project.Arrangements.FirstOrDefault() is not { } arr) continue;
            arrangements++;
            var beats = project.Beats.ToList();
            var level = arr.Levels[0];
            slides += level.Notes.Count(n => SlideHandShift.Of(n) != null) + level.Chords.Count(c => SlideHandShift.Of(c) != null);

            var found = validator.Validate(arr, beats).Where(i => i.Code == Code).ToList();
            if (found.Count > 0) firing++;
            foreach (var issue in found)
            {
                Count(reference, issue);
                var fix = IssueFixPlanner.Default(FixedChordNamingPolicy.Default, issue, arr, level, beats);
                if (fix == null) { fixNone++; continue; }
                var before = validator.Validate(arr, beats).Select(i => i.Code).ToHashSet();
                fix.Execute();
                var added = validator.Validate(arr, beats).Where(i => !before.Contains(i.Code)).Select(i => i.Code).Distinct().ToList();
                fix.Undo();
                if (added.Count == 0)
                {
                    fixedClean++;
                    continue;
                }

                fixDirty++;
                output.WriteLine($"fix adds {string.Join(",", added)} at {issue.TimeMs:0} ms");
            }

            var auto = new FretAnchorGenerationService().GenerateAnchors(level, chordTemplates: [.. arr.ChordTemplates],
                capo: arr.Capo, bassArrangement: a.GetProperty("kind").GetString() == "bass", tuning: arr);
            level.Anchors.Clear();
            foreach (var anchor in auto) level.Anchors.Add(anchor);
            foreach (var issue in validator.Validate(arr, beats).Where(i => i.Code == Code))
            {
                Count(generated, issue);
                if (samples.Count < 40) samples.Add($"{arrangements} {Context(level, issue)}");
            }
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{arrangements} arrangements, {slides} slides that move the hand, {firing} arrangements with {Code}"));
        output.WriteLine($"{Code} on the charters' anchors by distance: {Show(reference)}");
        output.WriteLine($"{Code} on auto FHP by distance: {Show(generated)}");
        output.WriteLine($"fix: {fixedClean} clean, {fixNone} none offered, {fixDirty} add another finding");
        foreach (var sample in samples) output.WriteLine(sample);
    }

    /// <summary>The slide, the anchors from a beat before it to four beats after, and the next sounds' frets.</summary>
    private static string Context(ChartLevel level, ArrangementIssue issue)
    {
        var slide = (issue.Note is { } n ? SlideHandShift.Of(n) : SlideHandShift.Of(issue.Chord!))!.Value;
        var from = slide.Start - new FractionalPosition(1);
        var to = slide.End + new FractionalPosition(4);
        var anchors = level.Anchors.Where(a => a.Position >= from && a.Position <= to).OrderBy(a => a.Position)
            .Select(a => $"{(a.Position < slide.Start ? "<" : a.Position < slide.End ? "~" : a.Position == slide.End ? "=" : ">")}{a.Fret}");
        var next = level.Notes.Where(x => x.Position >= slide.End).OrderBy(x => x.Position).Take(6)
            .Select(x => $"{x.StringIndex}:{x.Fret}{(x.Position == slide.End ? "*" : "")}{(x.SlideTo is { } t ? "/" + t : "")}");
        var shape = level.HandShapes.Any(h => h.Position <= slide.Start && h.EndPosition >= slide.End) ? " shape" : "";
        return $"{(issue.Chord != null ? "chord" : "note")} {slide.From}->{slide.To}{shape} anchors [{string.Join(" ", anchors)}] next [{string.Join(" ", next)}]";
    }

    private static void Count(SortedDictionary<int, int> byDistance, ArrangementIssue issue)
    {
        var slide = issue.Note is { } n ? SlideHandShift.Of(n) : SlideHandShift.Of(issue.Chord!);
        var distance = Math.Abs(slide!.Value.Shift);
        byDistance[distance] = byDistance.GetValueOrDefault(distance) + 1;
    }

    private static string Show(SortedDictionary<int, int> byDistance) =>
        $"{byDistance.Values.Sum()} total [{string.Join(", ", byDistance.Select(kv => $"{kv.Key} fret: {kv.Value}"))}]";
}
