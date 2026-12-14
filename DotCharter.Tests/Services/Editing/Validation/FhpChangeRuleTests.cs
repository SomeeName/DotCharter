using static DotCharter.Tests.Services.Editing.Validation.FhpHandFindingsTestKit;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     #1426, D125 to D127: an FHP that only widens past what it holds, an FHP identical to the one just before it, and a
///     one-fret move straight back each fire and their fix removes them; the cases the finished charts use (the FHP a
///     phrase needs of its own, a restatement a beat on, a width a note needs, a bounce that puts a note on the new index
///     or keeps one off the pinky) do not fire.
/// </summary>
public sealed class FhpChangeRuleTests
{
    [Fact]
    public void ARepeatedFhp_Fires_AndTheFixRemovesIt()
    {
        var (arrangement, level) = Chart();
        level.Anchors.Add(new FretAnchor(At(0), 7, 4));
        level.Anchors.Add(new FretAnchor(At(0, 1), 7, 4));
        Note(level, At(0), 7);
        Note(level, At(0, 1), 9);

        var finding = Assert.Single(Validate(arrangement), i => i.Code == "D126");
        Assert.Same(level.Anchors[1], finding.Anchor);
        Assert.Equal("This FHP repeats the one just before it (fret 7, width 4) and changes nothing.", finding.Message);
        FixClears(arrangement, level, "D126", "Inspector_IssueFix_RemoveExtraFhp", "0:7:4");
    }

    [Fact]
    public void TheFhpAPhraseNeeds_AndARestatementABeatOn_AreNotRepeats()
    {
        var (arrangement, level) = Chart();
        arrangement.EventPoints.Add(new EventPoint { Position = At(0, 1), Phrase = "next" });
        level.Anchors.Add(new FretAnchor(At(0), 7, 4));
        level.Anchors.Add(new FretAnchor(At(0, 1), 7, 4));
        Note(level, At(0), 7);
        Note(level, At(0, 1), 9);
        Assert.DoesNotContain(Validate(arrangement), i => i.Code == "D126");

        arrangement.EventPoints.RemoveAt(1);
        level.Anchors[1].Position = At(1);
        level.Notes[1].Position = At(1);
        Assert.DoesNotContain(Validate(arrangement), i => i.Code == "D126");
    }

    [Fact]
    public void AWidthNoNoteNeeds_Fires_AndTheFixRemovesIt_WhileANeededWidthDoesNot()
    {
        var (arrangement, level) = Chart();
        level.Anchors.Add(new FretAnchor(At(0), 7, 4));
        level.Anchors.Add(new FretAnchor(At(1), 7, 5));
        Note(level, At(0), 7);
        Note(level, At(1), 8);
        Note(level, At(2), 10);

        var finding = Assert.Single(Validate(arrangement), i => i.Code == "D125");
        Assert.Equal("This FHP stays on fret 7 and only changes the width from 4 to 5, which no note here needs.", finding.Message);
        FixClears(arrangement, level, "D125", "Inspector_IssueFix_RemoveExtraFhp", "0:7:4");

        Note(level, At(3), 11);
        Assert.DoesNotContain(Validate(arrangement), i => i.Code == "D125");
    }

    private static (Arrangement Arrangement, ChartLevel Level) Bounce(int middleNote)
    {
        // 13, then 14 for one note, then straight back to 13.
        var (arrangement, level) = Chart();
        level.Anchors.Add(new FretAnchor(At(0), 13, 4));
        level.Anchors.Add(new FretAnchor(At(1), 14, 4));
        level.Anchors.Add(new FretAnchor(At(2), 13, 4));
        Note(level, At(0), 13);
        Note(level, At(1), middleNote);
        Note(level, At(2), 13);
        return (arrangement, level);
    }

    [Fact]
    public void AOneFretBounce_Fires_AndTheFixRemovesBothShifts()
    {
        var (arrangement, level) = Bounce(15);
        var finding = Assert.Single(Validate(arrangement), i => i.Code == "D127");
        Assert.Same(level.Anchors[1], finding.Anchor);
        Assert.Equal("This FHP moves the hand from fret 13 to 14 and straight back, for notes that also fit the hand on fret 13.",
            finding.Message);
        FixClears(arrangement, level, "D127", "Inspector_IssueFix_RemoveExtraFhp", "0:13:4");
    }

    [Fact]
    public void ABounceThatPutsANoteOnTheNewIndex_OrKeepsOneOffThePinky_OrLasts_DoesNotFire()
    {
        Assert.DoesNotContain(Validate(Bounce(14).Arrangement), i => i.Code == "D127");
        Assert.DoesNotContain(Validate(Bounce(16).Arrangement), i => i.Code == "D127");

        var (arrangement, level) = Bounce(15);
        level.Anchors[2].Position = At(3);
        level.Notes[2].Position = At(3);
        Assert.DoesNotContain(Validate(arrangement), i => i.Code == "D127");
    }
}
