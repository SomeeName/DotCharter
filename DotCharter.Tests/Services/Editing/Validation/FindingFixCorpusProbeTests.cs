using System.Globalization;
using DotCharter.Services.Editing.Quality;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Tests.Services.Editing.Quality;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     Local probe: over the projects of the <c>TestData/RsCharter</c> corpus, how many findings of each code the
///     Issues-tab fixes added for D53, I42, D51, I43, I20, L15 and E06 clear, how many they offer no fix for, and how many
///     fixes would add another finding. Skips unless <c>DOTCHARTER_FIX_CORPUS_PROBE=1</c> and the corpus is present; asserts
///     nothing about the counts (the default-gate guards are <see cref="AnchorShiftFixesTests" />).
/// </summary>
public sealed class FindingFixCorpusProbeTests(ITestOutputHelper output)
{
    private const string ProbeVar = "DOTCHARTER_FIX_CORPUS_PROBE";
    private static readonly string[] Codes = ["D53", "I42", "D51", "I43", "I20", "L15", "E06"];

    [Fact]
    public void CountWhatEachNewFixClears()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable(ProbeVar) != "1", $"{ProbeVar} is not 1");
        var root = EofRoundTripCostProbeTests.FindCorpus();
        Assert.SkipWhen(root == null, "No RsCharter corpus (TestData/ is git-ignored).");

        var validator = new ArrangementValidationService(new FakeAppLogger());
        var reporter = new ChartQualityReporter(validator);
        var samples = new List<string>();
        var counts = Codes.ToDictionary(c => c, _ => new int[4]); // found, cleared, no fix, fix adds a finding
        foreach (var file in Directory.EnumerateFiles(root!, "project.rscp", SearchOption.AllDirectories))
        {
            ChartProject project;
            try { project = new RscpChartSerializer().Load(file); }
            catch (Exception) { continue; }
            foreach (var finding in reporter.Build(project).Findings.Where(f => f.Rule != null && Codes.Contains(f.Code)))
            {
                var row = counts[finding.Code];
                row[0]++;
                var arrangement = finding.Arrangement!;
                var level = finding.Level ?? ChartLevels.Hardest(arrangement);
                if (IssueFixPlanner.Default(FixedChordNamingPolicy.Default, finding.Rule!, arrangement, level, project.Beats, project) is not { } fix)
                {
                    row[2]++;
                    if (samples.Count < 40) samples.Add(Sample(finding, arrangement, level!, project.Beats));
                    continue;
                }

                var before = validator.Validate(arrangement, project.Beats).GroupBy(i => i.Code).ToDictionary(g => g.Key, g => g.Count());
                fix.Execute();
                var after = validator.Validate(arrangement, project.Beats).GroupBy(i => i.Code).ToDictionary(g => g.Key, g => g.Count());
                fix.Undo();
                var added = after.Where(kv => kv.Value > before.GetValueOrDefault(kv.Key)).Select(kv => kv.Key).ToList();
                if (added.Count > 0)
                {
                    row[3]++;
                    if (samples.Count < 40)
                        samples.Add($"adds {string.Join(",", added)}: " + Sample(finding, arrangement, level!, project.Beats));
                }
                else if (after.GetValueOrDefault(finding.Code) < before.GetValueOrDefault(finding.Code))
                {
                    row[1]++;
                }
            }
        }

        foreach (var (code, row) in counts)
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{code}: {row[0]} found, {row[1]} cleared, {row[2]} no fix, {row[3]} fix adds a finding"));
        }

        foreach (var sample in samples) output.WriteLine(sample);
    }

    // A finding with no fix: its time, level, the anchors and hand shapes near it, to read why.
    private static string Sample(QualityFinding finding, Arrangement arrangement, ChartLevel level, IList<BeatMarker> beats)
    {
        var ms = finding.TimeMs ?? 0;
        bool Near(FractionalPosition p) => Math.Abs(p.GetPositionMs(beats) - ms) < 3000;
        var anchors = level.Anchors.Where(a => Near(a.Position)).Select(a => $"{a.Position.GetPositionMs(beats):F0}:{a.Fret}w{a.Width}");
        var shapes = level.HandShapes.Where(h => Near(h.Position)).Select(h => $"{h.Position.GetPositionMs(beats):F0}-{h.EndPosition.GetPositionMs(beats):F0}");
        var sounds = level.Notes.Where(n => Near(n.Position)).Select(n => $"{n.Position.GetPositionMs(beats):F0}:{n.StringIndex}/{n.Fret}{n.Hopo}")
            .Concat(level.Chords.Where(c => Near(c.Position)).Select(c => $"{c.Position.GetPositionMs(beats):F0}:chord"));
        return string.Create(CultureInfo.InvariantCulture,
            $"{finding.Code} {ms:F0} level {arrangement.Levels.IndexOf(level)}/{arrangement.Levels.Count}: anchors [{string.Join(" ", anchors)}] shapes [{string.Join(" ", shapes)}] sounds [{string.Join(" ", sounds.Take(12))}]");
    }
}
