using System.Globalization;
using System.Text.Json;
using DotCharter.Services.Parsing.Xml;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     Local probe (#1372, #1373): counts the fingering findings (E04, I44, I46 and the unplayable-grip codes) over
///     finished charts, so a change to those rules can show its counts before and after. It reads a
///     <c>tools/chart-eval</c> corpus file named by <c>DOTCHARTER_GRIP_CORPUS</c> and skips without it. It asserts
///     nothing about the counts: the owner's corpus is not in the repo, and the default-gate guards are the rule
///     tests and the fixture test in <c>GripPlayabilityRuleTests</c>.
/// </summary>
public sealed class GripFindingsCorpusProbeTests(ITestOutputHelper output)
{
    private const string CorpusVariable = "DOTCHARTER_GRIP_CORPUS";

    private static readonly ArrangementIssueType[] Counted =
    [
        ArrangementIssueType.IndexFingerNotOnAnchorFret, ArrangementIssueType.PossiblyWrongChordFingering,
        ArrangementIssueType.FingeringAnchorMismatch, ArrangementIssueType.GripBarreOverLowerFret,
        ArrangementIssueType.GripCrossedFingers, ArrangementIssueType.GripFingerOnTwoFrets, ArrangementIssueType.GripStretchTooWide
    ];

    [Fact]
    public void CountTheFingeringFindingsOverTheCorpus()
    {
        var files = (Environment.GetEnvironmentVariable(CorpusVariable) ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(File.Exists).ToList();
        Assert.SkipWhen(files.Count == 0, $"{CorpusVariable} names no corpus file.");

        var counts = Counted.ToDictionary(t => t, _ => 0);
        var shapeE04 = 0;
        var shapeE04Inferred = 0;
        var arrangements = 0;
        var samples = new List<string>();
        foreach (var song in files.SelectMany(f => JsonDocument.Parse(File.ReadAllText(f)).RootElement.EnumerateArray()))
        {
            foreach (var a in song.GetProperty("arrangements").EnumerateArray())
            {
                ChartProject project;
                try { project = new XmlChartSerializer().Load(a.GetProperty("xml").GetString()!); }
                catch (Exception) { continue; }
                if (project.Arrangements.FirstOrDefault() is not { } arr) continue;
                arrangements++;
                var issues = new ArrangementValidationService(new FakeAppLogger()).Validate(arr, [.. project.Beats]);
                foreach (var issue in issues.Where(i => counts.ContainsKey(i.Type)))
                {
                    counts[issue.Type]++;
                    if (issue.Type == ArrangementIssueType.IndexFingerNotOnAnchorFret && issue.Chord == null)
                    {
                        shapeE04++;
                        if (issue.Message.Contains("(inferred)", StringComparison.Ordinal)) shapeE04Inferred++;
                        if (samples.Count < 20) samples.Add($"{arrangements} E04 shape: {Grip(arr, issue)} {ShapeContext(arr, issue)}");
                    }

                    if (issue.Type.GetCode() is "D114" or "D115" or "D116" or "D117" && samples.Count < 80)
                        samples.Add($"{arrangements} {issue.Type.GetCode()}: {Grip(arr, issue)} {issue.Message}");
                }
            }
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{arrangements} arrangements"));
        foreach (var (type, n) in counts) output.WriteLine($"{type.GetCode()} {type}: {n}");
        output.WriteLine($"E04 on a hand shape (no chord): {shapeE04}, {shapeE04Inferred} of them on an inferred index");
        foreach (var s in samples) output.WriteLine(s);
    }

    /// <summary>The anchor the finding names, the anchors that start inside the shape and the notes under it.</summary>
    private static string ShapeContext(Arrangement arr, ArrangementIssue issue)
    {
        var hs = issue.HandShape!;
        var level = arr.Levels.First(l => l.HandShapes.Contains(hs));
        var inside = level.Anchors.Where(a => hs.Covers(a.Position) && a.Position > hs.Position).Select(a => a.Fret);
        var notes = level.Notes.Where(n => hs.Covers(n.Position)).Select(n => $"{n.StringIndex}:{n.Fret}");
        var chords = level.Chords.Count(c => hs.Covers(c.Position));
        return $"anchor {issue.Anchor?.Fret}w{issue.Anchor?.Width} later [{string.Join(",", inside)}] notes [{string.Join(" ", notes.Take(8))}] chords {chords}";
    }

    /// <summary>The finding's grip as frets and fingers per string, low string first, for reading the samples.</summary>
    private static string Grip(Arrangement arr, ArrangementIssue issue)
    {
        var id = issue.Chord?.TemplateId ?? issue.HandShape?.TemplateId ?? -1;
        if (arr.FindChordTemplate(id) is not { } t) return "?";
        return string.Join(" ", t.Frets.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}:{kv.Value}/{t.GetFinger(kv.Key)}"));
    }
}
