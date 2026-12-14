using DotCharter.Services.Editing.FretAnchors;
using static DotCharter.Tests.Services.Editing.Validation.FhpHandFindingsTestKit;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     #1426, D124: the reported bass passage 9 9 9 8 from FHP 6 (pinky, pinky, pinky, ring, nothing on the index)
///     fires, and its fix moves the FHP to 8; a passage that uses the index, a run of only the ring finger and the
///     passage after auto FHP do not fire.
/// </summary>
public sealed class FingerRunRuleTests
{
    private const string Code = "D124";

    private static (Arrangement Arrangement, ChartLevel Level) Reported()
    {
        var (arrangement, level) = Chart(bass: true);
        level.Anchors.Add(new FretAnchor(At(0), 6, 4));
        Note(level, At(0), 9);
        Note(level, At(1), 9);
        Note(level, At(2), 9);
        Note(level, At(3), 8);
        return (arrangement, level);
    }

    [Fact]
    public void TheReportedPassage_Fires_OnItsFirstNote()
    {
        var (arrangement, level) = Reported();
        var finding = Assert.Single(Validate(arrangement), i => i.Code == Code);
        Assert.Same(level.Notes[0], finding.Note);
        Assert.Same(level.Anchors[0], finding.Anchor);
        Assert.Equal("4 notes in a row fall on the ring finger and pinky from FHP 6, while the lowest note here, fret 8, is "
                     + "not under the index finger. Move the FHP to fret 8 so the hand plays them with the lower fingers.",
            finding.Message);
    }

    [Fact]
    public void TheFix_MovesTheFhpOntoTheLowestNote()
    {
        var (arrangement, level) = Reported();
        FixClears(arrangement, level, Code, "Inspector_IssueFix_FhpToLowestNote", "0:8:4");
    }

    [Fact]
    public void WhenTheFhpBeforeIsAlreadyThere_TheFixRemovesTheLowOne()
    {
        var (arrangement, level) = Reported();
        level.Anchors.Insert(0, new FretAnchor(At(0), 8, 4));
        level.Anchors[1].Position = At(1);
        level.Notes[0].Fret = 8;
        FixClears(arrangement, level, Code, "Inspector_IssueFix_FhpToLowestNote", "0:8:4");
    }

    [Fact]
    public void APassageThatUsesTheIndex_ARingOnlyRun_AndAShortRun_DoNotFire()
    {
        var (arrangement, level) = Reported();
        Note(level, At(4), 6);
        Assert.DoesNotContain(Validate(arrangement), i => i.Code == Code);

        (arrangement, level) = Reported();
        foreach (var note in level.Notes) note.Fret = 8;
        Assert.DoesNotContain(Validate(arrangement), i => i.Code == Code);

        (arrangement, level) = Reported();
        level.Notes[1].Fret = 0;
        level.Notes[2].Fret = 0;
        Assert.DoesNotContain(Validate(arrangement), i => i.Code == Code);
    }

    [Fact]
    public void AutoFhp_OnTheReportedPassage_PutsTheIndexOnTheLowestNote()
    {
        var (arrangement, level) = Reported();
        var generated = new FretAnchorGenerationService().GenerateAnchors(level, bassArrangement: true);
        level.Anchors.Clear();
        foreach (var anchor in generated) level.Anchors.Add(anchor);

        Assert.DoesNotContain(Validate(arrangement), i => i.Code == Code);
        Assert.All(level.Anchors, a => Assert.Equal(8, a.Fret));
    }
}
