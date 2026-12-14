using DotCharter.Services.Parsing.Rscp;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     #1391: the charter's own charting rules (Settings ▸ Charting rules) are checked by the chart checker. Each
///     built-in rule has a chart that breaks it, which raises its finding only while the rule is on; and a project
///     saved with every rule on holds nothing about them, because the rules are app settings.
/// </summary>
public sealed class ChartingRulesRuleTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dotcharter_charting_rules_").FullName;

    public void Dispose() => BestEffortDelete.Directory(_dir);

    [Fact]
    public void APhraseWithoutASection_IsReported_OnlyWhileTheRuleIsOn()
    {
        var project = Project();
        var arrangement = project.Arrangements[0];
        arrangement.EventPoints.Add(new EventPoint { Phrase = "COUNT", Position = new FractionalPosition(0) });
        arrangement.EventPoints.Add(new EventPoint { Phrase = "intro", Section = "intro", Position = new FractionalPosition(2) });
        arrangement.EventPoints.Add(new EventPoint { Phrase = "riff", Position = new FractionalPosition(6) });
        arrangement.EventPoints.Add(new EventPoint { Phrase = "END", Position = new FractionalPosition(30) });

        Assert.Empty(Findings(project, Off(), ArrangementIssueType.RulePhraseWithoutSection));
        var finding = Assert.Single(Findings(project, On(r => r.PhraseHasSection = true), ArrangementIssueType.RulePhraseWithoutSection));
        Assert.Equal("D118", finding.Code);
        Assert.Equal(3000, finding.TimeMs);
        Assert.Equal(new object[] { "riff" }, finding.MessageArgs);
    }

    [Fact]
    public void ASilentSectionNotCalledNoguitar_IsReported_OnlyWhileTheRuleIsOn()
    {
        var project = Project();
        var arrangement = project.Arrangements[0];
        arrangement.EventPoints.Add(new EventPoint { Section = "intro", Position = new FractionalPosition(0) });
        arrangement.EventPoints.Add(new EventPoint { Section = "verse", Position = new FractionalPosition(4) });
        arrangement.EventPoints.Add(new EventPoint { Section = "noguitar", Position = new FractionalPosition(14) });
        AddNotes(arrangement.Levels[0], 4, 13);

        Assert.Empty(Findings(project, Off(), ArrangementIssueType.RuleEmptySectionNotNoguitar));
        var on = On(r => r.EmptySectionIsNoguitar = true);
        var finding = Assert.Single(Findings(project, on, ArrangementIssueType.RuleEmptySectionNotNoguitar));
        Assert.Equal("D119", finding.Code);
        Assert.Equal(0, finding.TimeMs);
        Assert.Equal(new object[] { "intro" }, finding.MessageArgs);

        arrangement.EventPoints[0].Section = "noguitar";
        Assert.Empty(Findings(project, on, ArrangementIssueType.RuleEmptySectionNotNoguitar));
    }

    [Fact]
    public void AnFhpShiftBetweenNotes_IsReported_OnlyWhileTheRuleIsOn()
    {
        var project = Project();
        var arrangement = project.Arrangements[0];
        var level = arrangement.Levels[0];
        arrangement.EventPoints.Add(new EventPoint { Phrase = "riff", Position = new FractionalPosition(0) });
        arrangement.EventPoints.Add(new EventPoint { Phrase = "riff", Position = new FractionalPosition(10) });
        foreach (var beat in new[] { 4, 5, 6, 8, 11 })
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(beat), Fret = 7, StringIndex = 2 });
        level.Anchors.Add(new FretAnchor(new FractionalPosition(4), 5));
        level.Anchors.Add(new FretAnchor(new FractionalPosition(7), 7)); // between the notes on beats 6 and 8
        level.Anchors.Add(new FretAnchor(new FractionalPosition(9), 7)); // restated, no shift
        level.Anchors.Add(new FretAnchor(new FractionalPosition(10), 3)); // a shift on a phrase start

        Assert.Empty(Findings(project, Off(), ArrangementIssueType.RuleFhpShiftOffNote));
        var finding = Assert.Single(Findings(project, On(r => r.FhpShiftOnNote = true), ArrangementIssueType.RuleFhpShiftOffNote));
        Assert.Equal("D120", finding.Code);
        Assert.Equal(3500, finding.TimeMs);
        Assert.Equal(new object[] { 7 }, finding.MessageArgs);
    }

    [Fact]
    public void AnFhpShiftAtTheEndOfAPitchedSlide_IsNotReported()
    {
        var project = Project();
        var arrangement = project.Arrangements[0];
        var level = arrangement.Levels[0];
        arrangement.EventPoints.Add(new EventPoint { Phrase = "riff", Position = new FractionalPosition(0) });
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(4), Fret = 5, StringIndex = 2 });
        // A slide from 5 to 7 over beat 5, then a note on 7: the hand arrives where the slide lands (D123 asks for this FHP).
        level.Notes.Add(new GuitarNote
        {
            Position = new FractionalPosition(5), Fret = 5, StringIndex = 2, SlideTo = 7, Sustain = new FractionalPosition(1)
        });
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(8), Fret = 7, StringIndex = 2 });
        level.Anchors.Add(new FretAnchor(new FractionalPosition(4), 5, 4));
        level.Anchors.Add(new FretAnchor(new FractionalPosition(6), 7, 4)); // on the slide's end, on no note

        Assert.Empty(Findings(project, On(r => r.FhpShiftOnNote = true), ArrangementIssueType.RuleFhpShiftOffNote));

        // The same shift one beat later sits on no slide end and still counts.
        level.Anchors[1].Position = new FractionalPosition(7);
        Assert.Single(Findings(project, On(r => r.FhpShiftOnNote = true), ArrangementIssueType.RuleFhpShiftOffNote));
    }

    [Fact]
    public void AOneFretFhpShift_IsReported_OnlyWhileTheRuleIsOn()
    {
        var project = Project();
        var level = project.Arrangements[0].Levels[0];
        AddNotes(level, 4, 8);
        level.Anchors.Add(new FretAnchor(new FractionalPosition(4), 5));
        level.Anchors.Add(new FretAnchor(new FractionalPosition(5), 6));
        level.Anchors.Add(new FretAnchor(new FractionalPosition(6), 3));
        level.Anchors.Add(new FretAnchor(new FractionalPosition(7), 3, 5)); // a width change only

        Assert.Empty(Findings(project, Off(), ArrangementIssueType.RuleOneFretFhpShift));
        var finding = Assert.Single(Findings(project, On(r => r.NoOneFretFhpShift = true), ArrangementIssueType.RuleOneFretFhpShift));
        Assert.Equal("D121", finding.Code);
        Assert.Equal(2500, finding.TimeMs);
        Assert.Equal(new object[] { 5, 6 }, finding.MessageArgs);
    }

    [Fact]
    public void AOneFretMoveStraightBack_IsLeftToD127_AndNotReportedTwice()
    {
        var project = Project();
        var level = project.Arrangements[0].Levels[0];
        // 13, one note under 14, back to 13: D127 reports the bounce, D121 neither of its two shifts.
        foreach (var (beat, fret) in new[] { (4, 13), (5, 15), (6, 13), (8, 14) })
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(beat), Fret = fret, StringIndex = 2 });
        level.Anchors.Add(new FretAnchor(new FractionalPosition(4), 13));
        level.Anchors.Add(new FretAnchor(new FractionalPosition(5), 14));
        level.Anchors.Add(new FretAnchor(new FractionalPosition(6), 13));
        level.Anchors.Add(new FretAnchor(new FractionalPosition(8), 14)); // a one-fret shift that stays

        var config = On(r => r.NoOneFretFhpShift = true);
        var oneFret = Assert.Single(Findings(project, config, ArrangementIssueType.RuleOneFretFhpShift));
        Assert.Equal(4000, oneFret.TimeMs);
        Assert.Equal(2500, Assert.Single(Findings(project, config, ArrangementIssueType.FhpOneFretBounce)).TimeMs);
    }

    [Fact]
    public void AToneOverTheEffectLimit_IsReported_OnlyWhileTheRuleIsOn()
    {
        var project = ToneConventionRuleTests.CreateProject();
        project.ToneDefinitions[1].Json = ToneConventionRuleTests.Gear(effects: 3);

        Assert.Empty(Findings(project, Off(r => r.MaxToneEffects = 2), ArrangementIssueType.RuleTooManyToneEffects));
        var finding = Assert.Single(Findings(project, On(r => r.LimitToneEffects = true, r => r.MaxToneEffects = 2),
            ArrangementIssueType.RuleTooManyToneEffects));
        Assert.Equal("D122", finding.Code);
        Assert.Equal(new object[] { "lead", 3, 2 }, finding.MessageArgs);
        Assert.Empty(Findings(project, On(r => r.LimitToneEffects = true, r => r.MaxToneEffects = 3),
            ArrangementIssueType.RuleTooManyToneEffects));
    }

    [Fact]
    public void EveryRule_IsOffByDefault()
    {
        var rules = new AppConfig().ChartingRules;

        Assert.False(rules.PhraseHasSection || rules.EmptySectionIsNoguitar || rules.FhpShiftOnNote
                     || rules.NoOneFretFhpShift || rules.LimitToneEffects);
        Assert.Equal(4, rules.MaxToneEffects);
        Assert.Equal("", rules.Notes);
    }

    [Fact]
    public void AProjectSavedWithEveryRuleOn_HoldsNothingAboutThem()
    {
        const string notes = "Phrases about every four measures (unique-rule-text-1391)";
        var project = Project();
        var arrangement = project.Arrangements[0];
        arrangement.Name = "Lead";
        arrangement.EventPoints.Add(new EventPoint { Phrase = "riff", Section = "intro", Position = new FractionalPosition(0) });
        arrangement.EventPoints.Add(new EventPoint { Phrase = "riff", Position = new FractionalPosition(6) });
        AddNotes(arrangement.Levels[0], 6, 8);
        var on = On(r => r.PhraseHasSection = true, r => r.EmptySectionIsNoguitar = true, r => r.FhpShiftOnNote = true,
            r => r.NoOneFretFhpShift = true, r => r.LimitToneEffects = true, r => r.MaxToneEffects = 1, r => r.Notes = notes);
        // The rules are live while the project is saved.
        Assert.NotEmpty(Findings(project, on, ArrangementIssueType.RulePhraseWithoutSection));

        var withRules = Path.Combine(_dir, "with.dcproj");
        var withoutRules = Path.Combine(_dir, "without.dcproj");
        new RscpChartSerializer().Save(withRules, project);
        Assert.Empty(Findings(project, Off(), ArrangementIssueType.RulePhraseWithoutSection));
        new RscpChartSerializer().Save(withoutRules, project);

        var text = File.ReadAllText(withRules);
        Assert.DoesNotContain("unique-rule-text-1391", text, StringComparison.Ordinal);
        foreach (var name in new[] { "ChartingRules", "PhraseHasSection", "EmptySectionIsNoguitar", "FhpShiftOnNote", "NoOneFretFhpShift", "MaxToneEffects" })
            Assert.DoesNotContain(name, text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(File.ReadAllBytes(withoutRules), File.ReadAllBytes(withRules));
    }

    private static FakeConfigurationService Off(params Action<ChartingRulesConfig>[] set) => Config(set);

    private static FakeConfigurationService On(params Action<ChartingRulesConfig>[] set) => Config(set);

    private static FakeConfigurationService Config(Action<ChartingRulesConfig>[] set)
    {
        var config = new FakeConfigurationService();
        foreach (var change in set) change(config.AppConfig.ChartingRules);
        return config;
    }

    private static IEnumerable<ArrangementIssue> Findings(ChartProject project, IConfigurationService config, ArrangementIssueType type) =>
        new ArrangementValidationService(new FakeAppLogger(), ArrangementValidationService.DefaultRules(config), config)
            .Validate(project.Arrangements[0], project.Beats, null, project)
            .Where(issue => issue.Type == type);

    private static void AddNotes(ChartLevel level, int fromBeat, int toBeat)
    {
        for (var beat = fromBeat; beat <= toBeat; beat++)
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(beat), Fret = 5, StringIndex = 2 });
    }

    // 40 beats, one every 500 ms, and one empty level.
    private static ChartProject Project()
    {
        var project = new ChartProject();
        for (var i = 0; i < 40; i++)
            project.Beats.Add(new BeatMarker { Time = i * 500 });
        var arrangement = new Arrangement();
        arrangement.Levels.Add(new ChartLevel());
        project.Arrangements.Add(arrangement);
        return project;
    }
}
