using System.Text.Json;
using DotCharter.Services.Editing.FretAnchors;
using DotCharter.Services.Parsing.Xml;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     Local probe (#1426): counts D124 to D127 (a ring-and-pinky run under a hand that sits too low, and the FHP
///     changes that do nothing: width only, repeat, one-fret bounce) over finished charts, on the charters' own anchors
///     and on the anchors auto FHP writes for the same notes, and how many the fix clears without a finding of another
///     code. It reads the <c>tools/chart-eval</c> corpus files named by <c>DOTCHARTER_GRIP_CORPUS</c> and skips without
///     them. It asserts nothing about the counts: the corpus is not in the repo, and the default-gate guards are
///     <c>FingerRunRuleTests</c>, <c>FhpChangeRuleTests</c> and <c>FhpGeneratorFindingsTests</c>.
/// </summary>
public sealed class FhpHandFindingsCorpusProbeTests(ITestOutputHelper output)
{
    private const string CorpusVariable = "DOTCHARTER_GRIP_CORPUS";
    private static readonly string[] Codes = ["D124", "D125", "D126", "D127"];

    [Fact]
    public void CountTheFhpHandFindingsOverTheCorpus()
    {
        var files = (Environment.GetEnvironmentVariable(CorpusVariable) ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(File.Exists).ToList();
        Assert.SkipWhen(files.Count == 0, $"{CorpusVariable} names no corpus file.");

        var validator = new ArrangementValidationService(new FakeAppLogger());
        var arrangements = 0;
        var reference = Codes.ToDictionary(c => c, _ => 0);
        var firing = Codes.ToDictionary(c => c, _ => 0);
        var generated = Codes.ToDictionary(c => c, _ => 0);
        var (fixedClean, fixNone, fixDirty) = (0, 0, 0);
        var (charterAnchors, autoAnchors) = (0, 0);
        var samples = new List<string>();
        var histogram = new SortedDictionary<string, int>();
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

            var found = validator.Validate(arr, beats).Where(i => Codes.Contains(i.Code)).ToList();
            foreach (var code in found.Select(i => i.Code).Distinct()) firing[code]++;
            foreach (var issue in found)
            {
                reference[issue.Code]++;
                if (issue.Code == "D126" && issue.Anchor is { } repeat)
                {
                    var previous = level.Anchors.Where(x => x.Position < repeat.Position).MaxBy(x => x.Position)!;
                    var gap = (repeat.Position - previous.Position).DoubleValue;
                    var between = level.Notes.Count(n => n.Position >= previous.Position && n.Position < repeat.Position)
                                  + level.Chords.Count(c => c.Position >= previous.Position && c.Position < repeat.Position);
                    var key = $"D126 gap {(gap <= 0.25 ? "<=.25" : gap <= 0.5 ? "<=.5" : gap <= 1 ? "<=1" : "<=2")} sounds {Math.Min(between, 3)}";
                    histogram[key] = histogram.GetValueOrDefault(key) + 1;
                }

                if (samples.Count < 60) samples.Add($"ref {arrangements} {issue.Code} {Context(level, issue, beats)}");
                var fix = IssueFixPlanner.Default(FixedChordNamingPolicy.Default, issue, arr, level, beats);
                if (fix == null)
                {
                    fixNone++;
                    continue;
                }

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
                output.WriteLine($"fix of {issue.Code} adds {string.Join(",", added)} at {issue.TimeMs:0} ms");
            }

            var auto = new FretAnchorGenerationService().GenerateAnchors(level, chordTemplates: [.. arr.ChordTemplates],
                capo: arr.Capo, bassArrangement: a.GetProperty("kind").GetString() == "bass", tuning: arr);
            charterAnchors += level.Anchors.Count;
            autoAnchors += auto.Count;
            level.Anchors.Clear();
            foreach (var anchor in auto) level.Anchors.Add(anchor);
            foreach (var issue in validator.Validate(arr, beats).Where(i => Codes.Contains(i.Code)))
            {
                generated[issue.Code]++;
                if (samples.Count < 80) samples.Add($"auto {arrangements} {issue.Code} {Context(level, issue, beats)}");
            }
        }

        output.WriteLine($"{arrangements} arrangements; anchors: charters' {charterAnchors}, auto {autoAnchors}");
        foreach (var code in Codes)
            output.WriteLine($"{code}: charters' FHPs {reference[code]} ({firing[code]} arrangements), auto FHP {generated[code]}");
        output.WriteLine($"fix: {fixedClean} clean, {fixNone} none offered, {fixDirty} add another finding");
        foreach (var kv in histogram) output.WriteLine($"{kv.Key}: {kv.Value}");
        foreach (var sample in samples.Where(x => !x.Contains("D126", StringComparison.Ordinal))) output.WriteLine(sample);
    }

    /// <summary>The anchors from two beats before the finding to two after, and the frets played there.</summary>
    private static string Context(ChartLevel level, ArrangementIssue issue, List<BeatMarker> beats)
    {
        var at = issue.Anchor?.Position ?? issue.Note!.Position;
        var from = at - new FractionalPosition(2);
        var to = at + new FractionalPosition(2);
        var anchors = level.Anchors.Where(a => a.Position >= from && a.Position <= to).OrderBy(a => a.Position)
            .Select(a => $"{(a.Position == at ? "*" : "")}{a.Fret}/{a.Width}");
        var frets = level.Notes.Select(n => (n.Position, Text: n.Fret.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            .Concat(level.Chords.Select(c => (c.Position, Text: "c" + string.Join(".", c.ChordNotes.Select(cn => cn.Fret)))))
            .Where(s => s.Position >= from && s.Position <= to).OrderBy(s => s.Position).Select(s => s.Text);
        return $"at {at.GetPositionMs(beats):0} anchors [{string.Join(" ", anchors)}] frets [{string.Join(" ", frets)}]";
    }
}
