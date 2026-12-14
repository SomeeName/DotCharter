using DotCharter.Presentation.Screens.Editor.Inspector;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.Tests.UI.ViewModels.Editor.Inspector;

/// <summary>The inspector's issue debounce and the selection's findings read off the issue list.</summary>
public sealed class SelectionIssuesFeedTests
{
    private sealed class ManualTimer : IDebounceTimer
    {
        public bool IsPending { get; private set; }

        public int Restarts { get; private set; }

        public event Action? Elapsed;

        public void Restart()
        {
            IsPending = true;
            Restarts++;
        }

        public void Stop() => IsPending = false;

        public void Fire()
        {
            IsPending = false;
            Elapsed?.Invoke();
        }
    }

    private sealed class Rig
    {
        public ManualTimer Timer { get; } = new();
        public List<ArrangementIssue> Issues { get; } = [];
        public List<GuitarNote> Notes { get; } = [];
        public List<Chord> Chords { get; } = [];
        public int Recomputes { get; private set; }
        public SelectionIssuesFeed Feed { get; }

        public Rig() => Feed = new SelectionIssuesFeed(Timer, () => Recomputes++, () => Issues, Notes, Chords, [],
            () => null, FakeLocalization.English());
    }

    [Fact]
    public void ARefresh_WaitsForTheDebounce()
    {
        var rig = new Rig();

        rig.Feed.ScheduleRefresh();
        rig.Feed.ScheduleRefresh();

        Assert.Equal(2, rig.Timer.Restarts);
        Assert.Equal(0, rig.Recomputes);

        rig.Timer.Fire();

        Assert.Equal(1, rig.Recomputes);
    }

    [Fact]
    public void Flush_RunsAQueuedPassNow_AndOnlyAQueuedOne()
    {
        var rig = new Rig();

        rig.Feed.Flush();
        Assert.Equal(0, rig.Recomputes);

        rig.Feed.ScheduleRefresh();
        rig.Feed.Flush();

        Assert.Equal(1, rig.Recomputes);
        Assert.False(rig.Timer.IsPending);
    }

    [Fact]
    public void Dispose_StopsTheDebounce()
    {
        var rig = new Rig();
        rig.Feed.ScheduleRefresh();

        rig.Feed.Dispose();
        rig.Timer.Fire();

        Assert.Equal(0, rig.Recomputes);
    }

    [Fact]
    public void OnlyTheSelectionsIssues_AreCounted_AndAChordsRepeatsFoldIntoOneRow()
    {
        var rig = new Rig();
        var chord = new Chord();
        var other = new Chord();
        rig.Chords.Add(chord);
        rig.Issues.Add(new ArrangementIssue(ArrangementIssueType.NoteFretBelowCapo, "behind the capo", Chord: chord, StringIndex: 1));
        rig.Issues.Add(new ArrangementIssue(ArrangementIssueType.NoteFretBelowCapo, "behind the capo", Chord: chord, StringIndex: 2));
        rig.Issues.Add(new ArrangementIssue(ArrangementIssueType.NoteFretBelowCapo, "behind the capo", Chord: other, StringIndex: 3));

        Assert.Equal(2, rig.Feed.Issues().Count);
        Assert.True(rig.Feed.HasIssues);
        Assert.Equal(1, rig.Feed.Count);
        Assert.Equal([1, 2], rig.Feed.Pips.Select(p => p.StringIndex).Order());
        Assert.Equal(InspectorIssueFieldMap.BlocksExport(ArrangementIssueType.NoteFretBelowCapo), rig.Feed.BlocksExport);
    }

    [Fact]
    public void TheFindings_AreMemoized_UntilInvalidated()
    {
        var rig = new Rig();
        var chord = new Chord();
        rig.Chords.Add(chord);
        Assert.False(rig.Feed.HasIssues);

        rig.Issues.Add(new ArrangementIssue(ArrangementIssueType.NoteFretBelowCapo, "behind the capo", Chord: chord, StringIndex: 1));
        Assert.False(rig.Feed.HasIssues);

        rig.Feed.Invalidate();
        Assert.True(rig.Feed.HasIssues);
    }
}
