using DotCharter.Services.Editing.ChordShapes;
namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     The D01 card's own fix (#1271): "tone not used by this arrangement" ticks that one tone, as
///     one undo step, through <see cref="IssueFixPlanner" /> so the fix menu, Fix all and the MCP step agree. It never
///     writes Base or A to D: export picks the slots.
/// </summary>
public sealed class ToneSlotFindingFixTests
{
    private static Arrangement WithChanges(params string[] toneNames)
    {
        var arr = new Arrangement { Name = "Lead" };
        arr.Levels.Add(new ChartLevel());
        for (var i = 0; i < toneNames.Length; i++)
            arr.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(i + 1), ToneName = toneNames[i] });
        return arr;
    }

    private static List<BeatMarker> Beats()
    {
        var beats = new List<BeatMarker>();
        for (var i = 0; i < 32; i++) beats.Add(new BeatMarker { Time = i * 500, Bpm = 120 });
        return beats;
    }

    private static ArrangementIssue D01(Arrangement arr, string tone) =>
        new ArrangementValidationService(new FakeAppLogger()).Validate(arr, Beats())
            .First(i => i.Type == ArrangementIssueType.ToneChangeWithoutMatchingTone && Equals(i.MessageArgs?[0], tone));

    [Fact]
    public void TheToneIsTicked_AndNoSlotIsWritten()
    {
        var arr = WithChanges("Overdrive");
        arr.ToneA = "Clean";
        var issue = D01(arr, "Overdrive");

        var action = IssueFixPlanner.Default(FixedChordNamingPolicy.Default, issue, arr, arr.Levels[0], Beats());

        Assert.NotNull(action);
        Assert.Empty(arr.ToneNames);
        action!.Execute();
        Assert.Equal(["Overdrive"], arr.ToneNames);
        Assert.Equal(["Clean", "", "", ""], [arr.ToneA, arr.ToneB, arr.ToneC, arr.ToneD]);
        Assert.False(IssueFixPlanner.CanOffer(FixedChordNamingPolicy.Default, issue, arr, arr.Levels[0], Beats()));
        Assert.DoesNotContain(new ArrangementValidationService(new FakeAppLogger()).Validate(arr, Beats()),
            i => i.Type == ArrangementIssueType.ToneChangeWithoutMatchingTone);
    }

    [Fact]
    public void FullSlotsNoLongerBlockTheFix()
    {
        var arr = WithChanges("Fifth");
        (arr.ToneA, arr.ToneB, arr.ToneC, arr.ToneD) = ("One", "Two", "Three", "Four");
        var issue = D01(arr, "Fifth");

        IssueFixPlanner.DeclareTone(issue, arr)!.Execute();

        Assert.Contains("Fifth", arr.ToneNames);
        Assert.Equal(["One", "Two", "Three", "Four"], [arr.ToneA, arr.ToneB, arr.ToneC, arr.ToneD]);
    }

    [Fact]
    public void UndoUnticksTheTone()
    {
        var arr = WithChanges("Overdrive");
        var issue = D01(arr, "Overdrive");
        var action = IssueFixPlanner.DeclareTone(issue, arr)!;

        action.Execute();
        action.Undo();

        Assert.Empty(arr.ToneNames);
        Assert.True(IssueFixPlanner.CanOffer(FixedChordNamingPolicy.Default, issue, arr, arr.Levels[0], Beats()));
    }
}
