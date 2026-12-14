using DotCharter.Services.Editing.Collisions;
using DotCharter.Services.Editing.Linking;
using DotCharter.Tests.Core.Linking;

namespace DotCharter.Tests.Services.State.Linking;

/// <summary>
///     A linked run holds whole measures from its start up to, but not including, its end. The
///     downbeat at the end is the first beat of the next measure: what sits there (a fret-hand
///     position, a chord, a hand shape) belongs to no copy, so an edit inside one copy never
///     reaches it in any copy.
/// </summary>
public sealed class LinkRunEndBoundaryTests
{
    private const int EndFret = 3;

    /// <summary>
    ///     Bars 1-2 and 9-10 linked, the same two-bar pattern in each. Bars 3 and 11 (each run's end)
    ///     start with a stored fret-hand position on fret 3 and a chord with its hand shape.
    /// </summary>
    private static (LinkHarness H, ChartLevel Level, LinkGroup Group) TwoRunsWithEventsAtTheirEnds()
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
        arrangement.ChordTemplates.Add(new ChordTemplate
        {
            Id = 1, Name = "G5",
            Frets = new Dictionary<int, int> { [0] = 3, [1] = 5, [2] = 5 },
            Fingers = new Dictionary<int, int> { [0] = 1, [1] = 3, [2] = 4 }
        });
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        project.Arrangements.Add(arrangement);

        level.Anchors.Add(new FretAnchor(LinkFixture.At(0, 0), 1));
        level.Notes.Add(LinkFixture.Note(LinkFixture.At(0, 1), 0, 1, 0));
        foreach (var bar in new[] { 1, 2, 9, 10 }) LinkFixture.AddPattern(level, bar, beats);
        foreach (var bar in new[] { 3, 11 })
        {
            level.Anchors.Add(new FretAnchor(LinkFixture.At(bar, 0), EndFret));
            level.Chords.Add(EndChord(bar));
            level.HandShapes.Add(new HandShape { Position = LinkFixture.At(bar, 0), EndPosition = LinkFixture.At(bar, 1), TemplateId = 1 });
        }

        // The last note of each run rings on over the end chord, past the run's end.
        foreach (var bar in new[] { 2, 10 })
        {
            var ringing = LinkFixture.Note(LinkFixture.At(bar, 3), 5, 0, 2);
            ringing.PassOtherNotes = true;
            level.Notes.Add(ringing);
        }

        // Unrelated music after each end bar, so the end bars are not repeats of anything.
        level.Notes.Add(LinkFixture.Note(LinkFixture.At(4, 0), 5, 1, 0));
        level.Notes.Add(LinkFixture.Note(LinkFixture.At(12, 0), 4, 2, 0));

        var h = new LinkHarness(project);
        ChartSpacingEnforcer.EnforceProject(project, h.Config);
        var requests = new[] { 1, 9 }.Select(m => new LinkRunRequest(h.Lead, LinkFixture.At(m, 0), LinkFixture.At(m + 2, 0))).ToList();
        Assert.Equal(LinkCreateRefusal.None, LinkGroupCreator.TryBuild(h.Project, requests, "Riff", h.Rule, out var link));
        Assert.True(h.History.Do(link!));
        return (h, LinkHarness.Hardest(h.Lead), h.Project.LinkGroups[^1]);
    }

    private static Chord EndChord(int bar)
    {
        var chord = new Chord { Position = LinkFixture.At(bar, 0), TemplateId = 1 };
        foreach (var (stringIndex, fret) in new[] { (0, 3), (1, 5), (2, 5) })
            chord.ChordNotes.Add(new ChordNote { StringIndex = stringIndex, Fret = fret, Sustain = LinkFixture.Beats(0.5) });
        return chord;
    }

    /// <summary>The anchors, chords and hand shapes stored at <paramref name="at" />, as text.</summary>
    private static string EventsAt(ChartLevel level, FractionalPosition at) =>
        string.Join(" ", level.Anchors.Where(a => a.Position == at).Select(a => $"A{a.Fret}/{a.Width}")
            .Concat(level.Chords.Where(c => c.Position == at)
                .Select(c => $"C{c.TemplateId}:" + string.Join(",", c.ChordNotes.Select(n => $"{n.StringIndex}={n.Fret}~{n.Sustain}"))))
            .Concat(level.HandShapes.Where(s => s.Position == at).Select(s => $"H{s.TemplateId}-{s.EndPosition}"))
            .Concat(level.Notes.Where(n => n.Position == at).Select(n => $"N{n.StringIndex}={n.Fret}")));

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    [InlineData(2, 2)]
    public void Editing_a_fret_hand_position_inside_one_copy_leaves_every_run_end_alone(int bar, double beat)
    {
        var (h, level, group) = TwoRunsWithEventsAtTheirEnds();
        var ends = new[] { 3, 11 }.ToDictionary(b => b, b => EventsAt(level, LinkFixture.At(b, 0)));
        var anchor = level.Anchors.Single(a => a.Position == LinkFixture.At(bar, beat));
        var moved = anchor.Clone();
        moved.Fret = 12;

        Assert.True(h.History.Do(new MutateAnchorsAction(level.Anchors, [anchor], [anchor.Clone()], [moved])));

        Assert.Equal(12, level.Anchors.Single(a => a.Position == LinkFixture.At(bar + 8, beat)).Fret);
        foreach (var (end, before) in ends) Assert.Equal(before, EventsAt(level, LinkFixture.At(end, 0)));
        Assert.Equal(2, group.Placements.Count);
    }

    [Fact]
    public void Editing_the_fret_hand_position_at_one_run_end_never_reaches_the_other_run_end()
    {
        var (h, level, group) = TwoRunsWithEventsAtTheirEnds();
        var other = EventsAt(level, LinkFixture.At(11, 0));
        var anchor = level.Anchors.Single(a => a.Position == LinkFixture.At(3, 0));
        var moved = anchor.Clone();
        moved.Fret = 12;

        Assert.True(h.History.Do(new MutateAnchorsAction(level.Anchors, [anchor], [anchor.Clone()], [moved])));

        Assert.Equal(other, EventsAt(level, LinkFixture.At(11, 0)));
        Assert.Equal(2, group.Placements.Count);
    }

    [Fact]
    public void Editing_the_chord_at_one_run_end_never_reaches_the_other_run_end()
    {
        var (h, level, group) = TwoRunsWithEventsAtTheirEnds();
        var other = EventsAt(level, LinkFixture.At(11, 0));
        var chord = level.Chords.Single(c => c.Position == LinkFixture.At(3, 0));
        var changed = chord.Clone();
        changed.ChordNotes[0].Fret = 4;

        Assert.True(h.History.Do(new MutateChordsAction(level.Chords, [chord], [chord.Clone()], [changed])));

        Assert.Equal(other, EventsAt(level, LinkFixture.At(11, 0)));
        Assert.Equal(2, group.Placements.Count);
    }

    [Fact]
    public void A_sustain_that_starts_inside_a_run_and_rings_past_its_end_is_still_copied()
    {
        var (h, level, group) = TwoRunsWithEventsAtTheirEnds();
        var held = LinkHarness.NoteAt(h.Lead, LinkFixture.At(2, 3), 5);
        Assert.True(held.Position + held.Sustain > LinkFixture.At(3, 0));

        Assert.True(h.Edit(h.Lead, held, n => n.Fret = 1, MergeVerbs.Fret));

        var copy = LinkHarness.NoteAt(h.Lead, LinkFixture.At(10, 3), 5);
        Assert.Equal(1, copy.Fret);
        Assert.Equal(held.Sustain, copy.Sustain);
        Assert.True(copy.Position + copy.Sustain > LinkFixture.At(11, 0));
        Assert.Equal(2, group.Placements.Count);
    }
}
