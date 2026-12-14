using DotCharter.Presentation.Screens.Dialogs;

namespace DotCharter.Tests.Presentation.Dialogs;

/// <summary>
///     The Issues tab said "Tone change to 'Overdrive' is not declared on this arrangement" while the
///     Tone designer's card showed Overdrive as set. The card now shows what the arrangement really uses
///     (its ticks), so the card and the rule agree, and ticking the tone on the card clears the finding.
/// </summary>
public sealed partial class ToneDesignerViewModelTests
{
    private static ChartProject OwnersGuitarCase()
    {
        var project = new ChartProject();
        for (var i = 0; i < 16; i++) project.Beats.Add(new BeatMarker { Time = i * 500.0, IsMeasure = i % 4 == 0, Bpm = 120 });
        var guitar = new Arrangement
        {
            ArrangementType = ArrangementType.Lead, Name = "Guitar",
            ToneBase = "Distortion", ToneA = "Acoustic", ToneB = "Lead", ToneC = "Distortion"
        };
        var level = new ChartLevel();
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(3), Fret = 5 });
        guitar.Levels.Add(level);
        guitar.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(5), ToneName = "Overdrive" });
        guitar.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(8), ToneName = "Overdrive" });
        guitar.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(11), ToneName = "Acoustic" });
        project.Arrangements.Add(guitar);
        foreach (var key in new[] { "Distortion", "Lead", "Overdrive" }) project.ToneDefinitions.Add(AuthoredTone(key, key));
        return project;
    }

    private static List<ArrangementIssue> Issues(ChartProject project) =>
        [.. new ArrangementValidationService(new FakeAppLogger()).Validate(project.Arrangements[0], project.Beats, null, project)];

    private static ToneDesignerToneMark Mark(ToneDesignerViewModel vm, string key) =>
        vm.Arrangements.Single().Tones.Single(m => m.Key == key);

    [Fact]
    public void AToneTheCardShowsUnticked_IsReportedAsUndeclared()
    {
        var project = OwnersGuitarCase();
        var vm = new Harness(project).Open();

        var undeclared = Issues(project).Where(i => i.Type == ArrangementIssueType.ToneChangeWithoutMatchingTone).ToList();

        Assert.NotEmpty(undeclared);
        Assert.False(Mark(vm, "Overdrive").IsTicked);
        Assert.True(Mark(vm, "Distortion").IsDefault);
    }

    [Fact]
    public void TickingTheTone_ClearsTheFinding_WithoutReopening()
    {
        var project = OwnersGuitarCase();
        var vm = new Harness(project).Open();

        Mark(vm, "Overdrive").IsTicked = true;
        var issues = Issues(project);

        Assert.DoesNotContain(issues, i => i.Type == ArrangementIssueType.ToneChangeWithoutMatchingTone);
        // The change to Acoustic, declared with no body, is the one D04, and its text says what the card says.
        var noBody = Assert.Single(issues, i => i.Type == ArrangementIssueType.ToneChangeWithoutDefinition);
        Assert.Contains("'Acoustic'", noBody.Message, StringComparison.Ordinal);
        Assert.Contains("default tone", noBody.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(issues, i => i.Type == ArrangementIssueType.DuplicateToneName);
    }
}
