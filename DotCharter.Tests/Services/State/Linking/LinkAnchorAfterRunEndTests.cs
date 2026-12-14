using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Collisions;
using DotCharter.Services.Editing.Linking;
using DotCharter.Tests.Core.Linking;
using DotCharter.Tests.Presentation.Dialogs;

namespace DotCharter.Tests.Services.State.Linking;

/// <summary>
///     A fret-hand position added from the FHP lane at a linked run's end beat, or just after it,
///     sits outside every copy: nothing is copied and no copy plays differently. A copy that
///     inherited its start hand across the gap keeps that hand, stored at its own start. One added
///     inside a copy still reaches the other copy.
/// </summary>
public sealed class LinkAnchorAfterRunEndTests
{
    /// <summary>
    ///     Bars 1-2 and 9-10 linked, the same two-bar pattern in each, plain music after both. Each
    ///     copy's hand ends where it started (fret 5), so the second copy stores no anchor at its
    ///     start: it inherits fret 5 from the end of the first copy, across the bars between them.
    /// </summary>
    private static (LinkHarness H, ChartLevel Level, LinkGroup Group, IChartEditorSurface Editor) TwoRuns()
    {
        var beats = LinkFixture.Beats(16, seed: null);
        var project = new ChartProject();
        foreach (var beat in beats) project.Beats.Add(beat);
        var arrangement = new Arrangement { Name = "Lead", StringCount = 6 };
        for (var i = 0; i < 6; i++) arrangement.TuningPitches.Add(new TuningOffset(0));
        arrangement.ChordTemplates.Add(new ChordTemplate
        {
            Id = 0, Name = "A5",
            Frets = new Dictionary<int, int> { [1] = 7, [2] = 9, [3] = 9 },
            Fingers = new Dictionary<int, int> { [1] = 1, [2] = 3, [3] = 4 }
        });
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        project.Arrangements.Add(arrangement);

        level.Anchors.Add(new FretAnchor(LinkFixture.At(0, 0), 1));
        level.Notes.Add(LinkFixture.Note(LinkFixture.At(0, 1), 0, 1, 0));
        foreach (var bar in new[] { 1, 2, 9, 10 }) LinkFixture.AddPattern(level, bar, beats);
        level.Anchors.Clear();
        level.Anchors.Add(new FretAnchor(LinkFixture.At(0, 0), 1));
        foreach (var bar in new[] { 1, 9 })
        {
            if (bar == 1) level.Anchors.Add(new FretAnchor(LinkFixture.At(bar, 0), 5));
            level.Anchors.Add(new FretAnchor(LinkFixture.At(bar, 2), 7));
            level.Anchors.Add(new FretAnchor(LinkFixture.At(bar + 1, 0), 5));
        }
        foreach (var bar in new[] { 3, 11 })
        {
            level.Notes.Add(LinkFixture.Note(LinkFixture.At(bar, 0), 5, 1, 0));
            level.Notes.Add(LinkFixture.Note(LinkFixture.At(bar, 1), 4, 2, 0));
        }

        var h = new LinkHarness(project);
        ChartSpacingEnforcer.EnforceProject(project, h.Config);
        var requests = new[] { 1, 9 }.Select(m => new LinkRunRequest(h.Lead, LinkFixture.At(m, 0), LinkFixture.At(m + 2, 0))).ToList();
        Assert.Equal(LinkCreateRefusal.None, LinkGroupCreator.TryBuild(h.Project, requests, "Riff", h.Rule, out var link));
        Assert.True(h.History.Do(link!));
        // The pin the link put at the second copy's start restates fret 5, so the redundant-anchor
        // clean-up may drop it; the chart this bug came from had none there.
        var pin = LinkHarness.Hardest(h.Lead).Anchors.Single(a => a.Position == LinkFixture.At(9, 0));
        Assert.True(h.History.Do(new RemoveAnchorsAction(LinkHarness.Hardest(h.Lead).Anchors, [pin])));
        var (editor, _) = RecordingProxy.Create<IChartEditorSurface>();
        return (h, LinkHarness.Hardest(h.Lead), h.Project.LinkGroups[^1], editor);
    }

    /// <summary>The stored anchors in bars [<paramref name="from" />, <paramref name="to" />), as text.</summary>
    private static string AnchorsIn(ChartLevel level, int from, int to) =>
        string.Join(" ", level.Anchors
            .Where(a => a.Position >= LinkFixture.At(from, 0) && a.Position < LinkFixture.At(to, 0))
            .OrderBy(a => a.Position)
            .Select(a => $"{a.Position}:{a.Fret}/{a.Width}"));

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.0 / 16)]
    [InlineData(0.5)]
    public void An_anchor_added_at_or_just_after_a_run_end_changes_no_copy(double beat)
    {
        var (h, level, group, editor) = TwoRuns();
        var first = AnchorsIn(level, 1, 3);
        var second = AnchorsIn(level, 9, 11);
        var keys = h.Keys(group);
        var reports = 0;
        h.History.LinksPropagated += r => reports += r.Count;

        var added = new FretAnchor(LinkFixture.At(3, beat), 12);
        Assert.True(h.History.Do(FhpAnchorEdit.Add(editor, added, level.Anchors)));

        Assert.Contains(added, level.Anchors);
        Assert.Equal(first, AnchorsIn(level, 1, 3));
        // The second copy keeps the hand it inherited: fret 5 is now stored at its own start.
        Assert.Equal($"{LinkFixture.At(9, 0)}:5/4 {second}", AnchorsIn(level, 9, 11));
        Assert.Equal(keys, h.Keys(group));
        Assert.Equal(0, reports);
        Assert.Equal(2, group.Placements.Count);

        h.History.Undo();
        Assert.DoesNotContain(added, level.Anchors);
        Assert.Equal(first, AnchorsIn(level, 1, 3));
        Assert.Equal(second, AnchorsIn(level, 9, 11));
    }

    [Fact]
    public void An_anchor_added_inside_a_run_still_reaches_the_other_copy()
    {
        var (h, level, group, editor) = TwoRuns();
        var reports = 0;
        h.History.LinksPropagated += r => reports += r.Count;

        Assert.True(h.History.Do(FhpAnchorEdit.Add(editor, new FretAnchor(LinkFixture.At(1, 1), 12), level.Anchors)));

        Assert.Contains(level.Anchors, a => a.Position == LinkFixture.At(9, 1) && a.Fret == 12);
        Assert.Equal(1, reports);
        Assert.Equal(2, group.Placements.Count);
    }
}
