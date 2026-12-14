using System.Globalization;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>Shared chart builders and the fix check for the #1426 finding tests (D124 to D127).</summary>
internal static class FhpHandFindingsTestKit
{
    public static readonly List<BeatMarker> Beats =
    [
        .. Enumerable.Range(0, 33).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120, IsMeasure = i % 4 == 0, BeatsInMeasure = 4 })
    ];

    public static FractionalPosition At(int beat, int half = 0) => new(beat, new Fraction(half, 2));

    /// <summary>One arrangement with one level and a phrase at the start.</summary>
    public static (Arrangement Arrangement, ChartLevel Level) Chart(bool bass = false)
    {
        var arrangement = bass ? new Arrangement { Name = "Bass", Tuning = ["E", "A", "D", "G"] } : new Arrangement { Name = "Lead" };
        arrangement.EventPoints.Add(new EventPoint { Position = At(0), Phrase = "riff" });
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        return (arrangement, level);
    }

    public static void Note(ChartLevel level, FractionalPosition at, int fret, int stringIndex = 1) =>
        level.Notes.Add(new GuitarNote { Position = at, StringIndex = stringIndex, Fret = fret });

    /// <summary>The checks with the D129 switch on: it is a charting rule, off until the charter turns it on.</summary>
    public static List<ArrangementIssue> Validate(Arrangement arrangement) => Validate(arrangement, microshiftOn: true);

    public static List<ArrangementIssue> Validate(Arrangement arrangement, bool microshiftOn)
    {
        var config = new FakeConfigurationService();
        config.AppConfig.ChartingRules.FhpOneNoteMicroshift = microshiftOn;
        return [.. new ArrangementValidationService(new FakeAppLogger(), ArrangementValidationService.DefaultRules(config), config).Validate(arrangement, Beats)];
    }

    public static string Anchors(ChartLevel level) =>
        string.Join(";", level.Anchors.OrderBy(a => a.Position).Select(a => $"{a.Position.DoubleValue.ToString(CultureInfo.InvariantCulture)}:{a.Fret}:{a.Width}"));

    /// <summary>
    ///     The default fix (what the Issues tab, fixFinding and fixAll run) of the one <paramref name="code" /> finding
    ///     clears it, leaves the <paramref name="expected" /> anchors, adds no finding of another code, and one undo
    ///     restores the chart.
    /// </summary>
    public static void FixClears(Arrangement arrangement, ChartLevel level, string code, string fixKey, string expected)
    {
        var before = Validate(arrangement);
        var finding = Assert.Single(before, i => i.Code == code);
        Assert.Equal(InspectorField.Anchor, InspectorIssueFieldMap.Map(finding.Type));
        Assert.True(IssueFixPlanner.CanOffer(FixedChordNamingPolicy.Default, finding, arrangement, level, Beats));
        Assert.Equal(fixKey, IssueFixPreview.Of(FixedChordNamingPolicy.Default, finding, arrangement, level, Beats)!.Fix.Key);
        var fix = IssueFixPlanner.Default(FixedChordNamingPolicy.Default, finding, arrangement, level, Beats);
        Assert.NotNull(fix);
        var anchorsBefore = Anchors(level);

        fix.Execute();
        var after = Validate(arrangement);
        Assert.DoesNotContain(after, i => i.Code == code);
        foreach (var issue in after) Assert.Contains(before, i => i.Code == issue.Code);
        Assert.Equal(expected, Anchors(level));

        fix.Undo();
        Assert.Equal(anchorsBefore, Anchors(level));
    }
}
