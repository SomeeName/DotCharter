using System.Text.RegularExpressions;
using DotCharter.Core.Linking;
using DotCharter.Services.Editing.Linking;

namespace DotCharter.Tests.Services.State.Linking;

/// <summary>
///     A riff of eight eighth notes played in bars 1, 3, 5 and 7 (indexes 0, 2, 4, 6), bar 5 with one slipped note,
///     and an unrelated riff in bar 8. Shared by the near-repeat tests and the MCP tests.
/// </summary>
internal static class NearRepeatChart
{
    public static readonly int[] Strings = [2, 2, 3, 3, 3, 3, 2, 2];
    public static readonly int[] Frets = [5, 7, 5, 7, 8, 7, 5, 3];

    /// <summary>The note of the riff that bar 5 (index 4) plays wrong, and the fret it plays instead.</summary>
    public const int SlipNote = 4;
    public const int SlipFret = 9;

    public static FractionalPosition At(int measure, int eighth) => new(measure * 4 + eighth / 2, new Fraction(eighth % 2, 2));

    /// <summary>Fills <paramref name="level" />; <paramref name="slip" /> false plays bar 5 exactly.</summary>
    public static void Fill(ChartLevel level, bool slip = true)
    {
        foreach (var bar in new[] { 0, 2, 4, 6 })
        {
            for (var i = 0; i < 8; i++)
            {
                var fret = slip && bar == 4 && i == SlipNote ? SlipFret : Frets[i];
                level.Notes.Add(new GuitarNote { Position = At(bar, i), StringIndex = Strings[i], Fret = fret });
            }
        }

        for (var i = 0; i < 8; i++) level.Notes.Add(new GuitarNote { Position = At(7, i), StringIndex = 0, Fret = i });
        var sorted = level.Notes.OrderBy(n => n.Position).ToList();
        level.Notes.Clear();
        foreach (var note in sorted) level.Notes.Add(note);
    }

    public static ChartProject Project(bool slip = true)
    {
        var project = new ChartProject();
        for (var beat = 0; beat <= 32; beat++)
            project.Beats.Add(new BeatMarker { Time = beat * 500.0, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4, NoteDenominator = 4 });
        var arrangement = new Arrangement { Name = "Lead", StringCount = 6 };
        for (var i = 0; i < 6; i++) arrangement.TuningPitches.Add(new TuningOffset(0));
        var level = new ChartLevel();
        Fill(level, slip);
        arrangement.Levels.Add(level);
        project.Arrangements.Add(arrangement);
        return project;
    }

    /// <summary>What bar <paramref name="measure" /> plays: onset in the bar, string and fret of every note.</summary>
    public static string Bar(Arrangement arrangement, int measure) => string.Join(" ", arrangement.Levels[0].Notes
        .Where(n => n.Position >= new FractionalPosition(measure * 4) && n.Position < new FractionalPosition(measure * 4 + 4))
        .Select(n => Onset(n.Position - new FractionalPosition(measure * 4)) + $":{n.StringIndex}/{n.Fret}"));

    private static string Onset(FractionalPosition rel) => $"{rel.BeatId}+{rel.Fraction}";

    public static MeasureContentIndex Index(ChartProject project) =>
        new(project.Arrangements[0], project.Arrangements[0].Levels[0], project.Beats, MeasureContentOptions.SoundsOnly);
}

/// <summary>#1584 (find bars that nearly repeat a riff) and #1585 (copy a bar to its near repeats).</summary>
public sealed class NearRepeatTests
{
    [Fact]
    public void Four_copies_of_a_riff_one_with_a_changed_note_report_that_copy_and_that_note()
    {
        var project = NearRepeatChart.Project();

        var group = Assert.Single(NearRepeatFinder.Find(NearRepeatChart.Index(project)));

        Assert.Equal([0, 2, 6], group.ReferenceMeasures);
        var bar = Assert.Single(group.Variants);
        Assert.Equal(4, bar.Measure);
        var note = Assert.Single(bar.Differences);
        Assert.Equal(new Fraction(2, 1), note.Beat);
        Assert.Equal(NearRepeatChart.SlipFret, Assert.IsType<GuitarNote>(note.Other).Fret);
        Assert.Equal(NearRepeatChart.Frets[NearRepeatChart.SlipNote], Assert.IsType<GuitarNote>(note.Reference).Fret);
    }

    [Fact]
    public void Exact_repeats_are_not_near_repeats()
    {
        var project = NearRepeatChart.Project(slip: false);

        Assert.Empty(NearRepeatFinder.Find(NearRepeatChart.Index(project)));
        Assert.Empty(NearRepeatFinder.NearRepeatsOf(NearRepeatChart.Index(project), 0));
        Assert.DoesNotContain(Validate(project), i => i.Type == ArrangementIssueType.NearRepeatBar);
    }

    [Fact]
    public void Tiny_timing_jitter_does_not_make_a_near_repeat()
    {
        var project = NearRepeatChart.Project(slip: false);
        var note = project.Arrangements[0].Levels[0].Notes.First(n => n.Position == NearRepeatChart.At(4, 3));
        note.Position += new Fraction(1, 480);

        Assert.Empty(NearRepeatFinder.Find(NearRepeatChart.Index(project)));
    }

    [Fact]
    public void The_rule_reports_D134_on_the_slipped_note_with_the_riff_bars()
    {
        var project = NearRepeatChart.Project();
        var slipped = project.Arrangements[0].Levels[0].Notes.Single(n => n.Fret == NearRepeatChart.SlipFret);

        var finding = Assert.Single(Validate(project), i => i.Type == ArrangementIssueType.NearRepeatBar);

        Assert.Equal("D134", finding.Code);
        Assert.Same(slipped, finding.Note);
        Assert.Equal(ArrangementIssueSeverity.Warning, finding.Severity);
        Assert.Contains("Bar 5", finding.Message);
        Assert.Contains("1, 3, 7", finding.Message);
        Assert.Contains("4/9", finding.Message);
        Assert.Contains("4/8", finding.Message);
    }

    /// <summary>#1869: bar 5 plays the riff's own strings and frets, but one note differs in something the string/fret text leaves out.</summary>
    public static TheoryData<string, string> SameFretsDifferences => new()
    {
        { "technique", "technique is different" },
        { "bend", "bend is different" },
        { "chord", "one is a chord and the other a single note" }
    };

    [Theory]
    [MemberData(nameof(SameFretsDifferences))]
    public void A_difference_the_string_fret_text_cannot_show_is_named_in_the_message(string difference, string expected)
    {
        var project = SameFretsProject(difference);

        var finding = Assert.Single(Validate(project), i => i.Type == ArrangementIssueType.NearRepeatBar);

        Assert.Contains("is the same, but", finding.Message);
        Assert.Contains(expected, finding.Message);
    }

    [Theory]
    [InlineData("technique")]
    [InlineData("bend")]
    [InlineData("chord")]
    public void No_D134_message_prints_the_same_text_on_both_sides(string difference)
    {
        var findings = Validate(SameFretsProject(difference)).Where(i => i.Type == ArrangementIssueType.NearRepeatBar).ToList();

        Assert.NotEmpty(findings);
        Assert.DoesNotMatch(new Regex(@"plays (\S+) where they play \1\b"), string.Join("\n", findings.Select(f => f.Message)));
    }

    /// <summary>#1878: two short chords in the copies against one held chord with a slide-off in the variant is ONE change, so ONE finding.</summary>
    [Fact]
    public void A_held_chord_with_a_slide_off_in_place_of_two_short_chords_is_one_finding_naming_both_parts()
    {
        var project = NearRepeatChart.Project(slip: false);
        var level = project.Arrangements[0].Levels[0];
        foreach (var bar in new[] { 0, 2, 4, 6 })
        {
            foreach (var eighth in new[] { 6, 7 })
            {
                var note = level.Notes.Single(n => n.Position == NearRepeatChart.At(bar, eighth));
                level.Notes.Remove(note);
                if (bar == 4 && eighth == 7) continue;
                var chord = new Chord { Position = note.Position, TemplateId = -1 };
                chord.ChordNotes.Add(new ChordNote { StringIndex = 3, Fret = 8, UnpitchedSlide = bar == 4, SlideTo = bar == 4 ? 12 : null });
                chord.ChordNotes.Add(new ChordNote { StringIndex = 1, Fret = 6, UnpitchedSlide = bar == 4, SlideTo = bar == 4 ? 10 : null });
                level.Chords.Add(chord);
            }
        }

        var finding = Assert.Single(Validate(project), i => i.Type == ArrangementIssueType.NearRepeatBar);

        Assert.Contains("Bar 5", finding.Message);
        Assert.Contains("is the same, but", finding.Message);
        Assert.Contains("technique is different", finding.Message);
        Assert.Contains("where they play 4/8+2/6", finding.Message);
    }

    [Fact]
    public void Two_unrelated_differences_far_apart_in_one_bar_stay_two_findings()
    {
        var project = NearRepeatChart.Project();
        var first = project.Arrangements[0].Levels[0].Notes.Single(n => n.Position == NearRepeatChart.At(4, 0));
        first.Fret = 12;

        var findings = Validate(project).Where(i => i.Type == ArrangementIssueType.NearRepeatBar).ToList();

        Assert.Equal(2, findings.Count);
    }

    private static ChartProject SameFretsProject(string difference)
    {
        var project = NearRepeatChart.Project(slip: false);
        var level = project.Arrangements[0].Levels[0];
        var note = level.Notes.Single(n => n.Position == NearRepeatChart.At(4, NearRepeatChart.SlipNote));
        switch (difference)
        {
            case "technique": note.Mute = MuteType.Palm; break;
            case "bend": note.BendValues.Add(new BendValue(note.Position, 1)); break;
            default:
                level.Notes.Remove(note);
                var chord = new Chord { Position = note.Position, TemplateId = -1 };
                chord.ChordNotes.Add(new ChordNote { StringIndex = note.StringIndex, Fret = note.Fret });
                level.Chords.Add(chord);
                break;
        }

        return project;
    }

    [Fact]
    public void Fixing_one_copy_carries_the_fix_to_the_near_copies_only_and_undo_restores_them_all()
    {
        var h = new LinkHarness(NearRepeatChart.Project());
        var lead = h.Lead;
        var before = Enumerable.Range(0, 8).Select(m => NearRepeatChart.Bar(lead, m)).ToList();
        // The charter fixes bar 1: its second note is fret 6, not 7. Bars 3, 5 and 7 are now near copies of it.
        var fixedNote = lead.Levels[0].Notes.Single(n => n.Position == NearRepeatChart.At(0, 1));
        h.History.Do(h.Mutate(lead, fixedNote, n => n.Fret = 6));
        var source = NearRepeatChart.Bar(lead, 0);

        var plan = NearRepeatCopy.Plan(h.Project, lead, NearRepeatChart.At(0, 3), NearRepeatCopyMode.Bar, link: false, h.Rule);

        Assert.Equal([2, 4, 6], plan.Measures);
        Assert.True(h.History.Do(plan.Action!));
        foreach (var m in new[] { 2, 4, 6 })
            Assert.Equal(source, NearRepeatChart.Bar(lead, m));
        // The unrelated riff and the empty bars are untouched.
        foreach (var m in new[] { 1, 3, 5, 7 })
            Assert.Equal(before[m], NearRepeatChart.Bar(lead, m));

        h.History.Undo();
        foreach (var m in new[] { 2, 4, 6 })
            Assert.Equal(before[m], NearRepeatChart.Bar(lead, m));
    }

    [Fact]
    public void Edited_notes_mode_swaps_only_the_differing_notes()
    {
        var h = new LinkHarness(NearRepeatChart.Project());
        var lead = h.Lead;
        var untouched = lead.Levels[0].Notes.Single(n => n.Position == NearRepeatChart.At(4, 0));

        var plan = NearRepeatCopy.Plan(h.Project, lead, NearRepeatChart.At(0, 0), NearRepeatCopyMode.EditedNotes, link: false, h.Rule);

        Assert.Equal([4], plan.Measures);
        Assert.True(h.History.Do(plan.Action!));
        Assert.Equal(NearRepeatChart.Bar(lead, 0), NearRepeatChart.Bar(lead, 4));
        Assert.Contains(untouched, lead.Levels[0].Notes);
        h.History.Undo();
        Assert.Contains(lead.Levels[0].Notes, n => n.Fret == NearRepeatChart.SlipFret);
    }

    [Fact]
    public void Copy_with_link_links_the_source_and_its_copies()
    {
        var h = new LinkHarness(NearRepeatChart.Project());

        var plan = NearRepeatCopy.Plan(h.Project, h.Lead, NearRepeatChart.At(0, 0), NearRepeatCopyMode.Bar, link: true, h.Rule);

        Assert.Equal(LinkCreateRefusal.None, plan.LinkRefusal);
        Assert.True(h.History.Do(plan.Action!));
        Assert.Equal(2, h.Project.LinkGroups.Single().Placements.Count);
        h.History.Undo();
        Assert.Empty(h.Project.LinkGroups);
    }

    // D134 is a charting rule, off until the charter turns it on; these tests turn it on.
    private static List<ArrangementIssue> Validate(ChartProject project, bool on = true)
    {
        var config = new FakeConfigurationService();
        config.AppConfig.ChartingRules.NearRepeatBar = on;
        return [.. new ArrangementValidationService(new FakeAppLogger(), ArrangementValidationService.DefaultRules(config), config)
            .Validate(project.Arrangements[0], project.Beats)];
    }

    [Fact]
    public void TheNearRepeatCheck_IsOffUntilItsSwitchIsOn_ForNewAndOldConfigs()
    {
        var project = NearRepeatChart.Project();
        Assert.Single(Validate(project), i => i.Type == ArrangementIssueType.NearRepeatBar);
        Assert.DoesNotContain(Validate(project, on: false), i => i.Type == ArrangementIssueType.NearRepeatBar);
        Assert.False(new ChartingRulesConfig().NearRepeatBar);
        Assert.False(System.Text.Json.JsonSerializer.Deserialize<ChartingRulesConfig>("{\"PhraseHasSection\":true}")!.NearRepeatBar);
        Assert.DoesNotContain(new ArrangementValidationService(new FakeAppLogger()).Validate(project.Arrangements[0], project.Beats),
            i => i.Type == ArrangementIssueType.NearRepeatBar);
    }
}
