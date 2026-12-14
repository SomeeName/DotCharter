using DotCharter.Services.Editing.Fixing;

namespace DotCharter.Tests.Services.Editing;

/// <summary>
///     Auto-Fix ticks the tones the chart's own tone changes already name.
///     <para>
///         D01 ("tone change to 'X' names a tone this arrangement does not use") was
///         raised by validation and actionable by nothing: Auto-Fix had ten
///         fixers and none of them touched tones. Placing a tone change is the
///         natural way to author tones, so a charter ends up with changes to
///         "Clean" and "Overdrive" and identical errors stating a fact rather
///         than a remedy.
///     </para>
///     <para>
///         The game cannot switch to a tone the arrangement does not use. Auto-Fix
///         ticks the tone; export then gives it a slot (the slot planner), so
///         nothing here writes Base or A to D any more.
///     </para>
/// </summary>
public sealed class ToneSlotAutoFixTests
{
    private static Arrangement WithChanges(params string[] toneNames)
    {
        var arr = new Arrangement { Name = "Lead" };
        arr.Levels.Add(new ChartLevel());
        for (var i = 0; i < toneNames.Length; i++)
        {
            arr.ToneChanges.Add(new ToneChange
            {
                Position = new FractionalPosition(i + 1), ToneName = toneNames[i]
            });
        }

        return arr;
    }

    private static ArrangementFixResult Fix(Arrangement arr)
    {
        var result = new ArrangementFixResult();
        new ArrangementAutoFixService(TestChordNaming.Policy).Fix(arr, result);
        return result;
    }

    /// <summary>The reported case: two named changes, nothing ticked.</summary>
    [Fact]
    public void TheTonesAChangeNamesAreTicked_AndNoSlotIsWritten()
    {
        var arr = WithChanges("Clean", "Overdrive");

        Fix(arr);

        Assert.Equal(["Clean", "Overdrive"], arr.ToneNames);
        Assert.Equal("", arr.ToneA);
        Assert.Equal("", arr.ToneB);
    }

    /// <summary>The ticks follow the song: the tone it reaches FIRST is ticked first,
    /// not the first one the collection happens to hold.</summary>
    [Fact]
    public void TicksFollowFirstUseOrderNotCollectionOrder()
    {
        var arr = new Arrangement { Name = "Lead" };
        arr.Levels.Add(new ChartLevel());
        arr.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(9), ToneName = "Late" });
        arr.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(2), ToneName = "Early" });

        Fix(arr);

        Assert.Equal(["Early", "Late"], arr.ToneNames);
        Assert.Equal(["Early", "Late"], ToneSlotPlanner.Plan(arr).Slots);
    }

    [Fact]
    public void ARepeatedToneIsTickedOnce()
    {
        var arr = WithChanges("Clean", "Overdrive", "Clean", "Overdrive");

        Assert.Equal(2, Fix(arr).Changes["tonesDeclared"]);
        Assert.Equal(["Clean", "Overdrive"], arr.ToneNames);
    }

    /// <summary>
    ///     An old slot entry is an authoring decision and may own a body in the
    ///     Tone Designer, so ticking must never overwrite or drop one: it is ticked
    ///     too and keeps its place ahead of the new tone.
    /// </summary>
    [Fact]
    public void AnOldSlotIsNeverOverwritten_ItIsTickedAndKeepsItsPlace()
    {
        var arr = WithChanges("Clean");
        arr.ToneA = "Acoustic";

        Fix(arr);

        Assert.Equal("Acoustic", arr.ToneA);
        Assert.Equal(["Acoustic", "Clean"], arr.ToneNames);
        Assert.Equal(["Acoustic", "Clean"], ToneSlotPlanner.Plan(arr).Slots);
    }

    [Fact]
    public void AToneAlreadyTickedIsLeftAlone()
    {
        var arr = WithChanges("Clean");
        arr.ToneNames.Add("Clean");

        Assert.Equal(0, Fix(arr).Changes.GetValueOrDefault("tonesDeclared")); // Add() drops zeroes
        Assert.Equal(["Clean"], arr.ToneNames);
        Assert.Equal("", arr.ToneA);
    }

    /// <summary>Four slots are no longer a limit on ticking: the fifth distinct tone is
    /// ticked too and the planner gives it slot E. Whether the game switches to it
    /// without the mod is the D111 note's business, not D01's.</summary>
    [Fact]
    public void PastFourDistinctTonesTheRestAreTickedToo()
    {
        var arr = WithChanges("One", "Two", "Three", "Four", "Five");

        Assert.Equal(5, Fix(arr).Changes["tonesDeclared"]);
        Assert.Equal(["One", "Two", "Three", "Four", "Five"], ToneSlotPlanner.Plan(arr).Slots);

        var issues = new ArrangementValidationService(new FakeAppLogger()).Validate(arr, Beats());
        Assert.DoesNotContain(issues, i => i.Type == ArrangementIssueType.ToneChangeWithoutMatchingTone);
    }

    [Fact]
    public void AnUnnamedChangeIsNotInvented()
    {
        var arr = WithChanges("");

        Assert.Equal(0, Fix(arr).Changes.GetValueOrDefault("tonesDeclared")); // Add() drops zeroes
        Assert.Empty(arr.ToneNames);
    }

    /// <summary>Auto-Fix clears the errors it was offered for — the whole point.</summary>
    [Fact]
    public void AfterTheFixTheChartNoLongerReportsUndeclaredTones()
    {
        var arr = WithChanges("Clean", "Overdrive", "Clean");
        var before = new ArrangementValidationService(new FakeAppLogger()).Validate(arr, Beats());
        Assert.Equal(3, before.Count(i => i.Type == ArrangementIssueType.ToneChangeWithoutMatchingTone));

        Fix(arr);

        var after = new ArrangementValidationService(new FakeAppLogger()).Validate(arr, Beats());
        Assert.DoesNotContain(after, i => i.Type == ArrangementIssueType.ToneChangeWithoutMatchingTone);
    }

    // ---- the message -----------------------------------------------------

    /// <summary>
    ///     The message has to name a REMEDY. "has no matching tone declared on
    ///     the arrangement (starting tone, base or A–D slots)" stated the fault
    ///     twice and the cure never.
    /// </summary>
    [Fact]
    public void TheMessageSaysWhatToDoWhileSlotsAreFree()
    {
        var arr = WithChanges("Clean");

        var issue = new ArrangementValidationService(new FakeAppLogger()).Validate(arr, Beats())
            .First(i => i.Type == ArrangementIssueType.ToneChangeWithoutMatchingTone);

        Assert.Contains("Tone designer", issue.Message, StringComparison.Ordinal);
        Assert.Contains("Auto-fix", issue.Message, StringComparison.Ordinal);
    }

    /// <summary>Full A to D slots no longer change the remedy: ticking has no four-slot
    /// limit, so the message still offers Auto-fix and never asks to reuse a slot.</summary>
    [Fact]
    public void TheMessageStillOffersAutoFixWhenTheOldSlotsAreFull()
    {
        var arr = WithChanges("Fifth");
        arr.ToneA = "One";
        arr.ToneB = "Two";
        arr.ToneC = "Three";
        arr.ToneD = "Four";

        var issue = new ArrangementValidationService(new FakeAppLogger()).Validate(arr, Beats())
            .First(i => i.Type == ArrangementIssueType.ToneChangeWithoutMatchingTone);

        Assert.Contains("Auto-fix", issue.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("reuse", issue.Message, StringComparison.Ordinal);
        Assert.Contains("Fifth", issue.Message, StringComparison.Ordinal);
    }

    private static List<BeatMarker> Beats()
    {
        var beats = new List<BeatMarker>();
        for (var i = 0; i < 32; i++) beats.Add(new BeatMarker { Time = i * 500, Bpm = 120 });
        return beats;
    }
}
