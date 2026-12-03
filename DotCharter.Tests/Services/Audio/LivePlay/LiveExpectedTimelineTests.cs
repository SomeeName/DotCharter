using DotCharter.Services.Audio.LivePlay;

namespace DotCharter.Tests.Services.Audio.LivePlay;

/// <summary>
///     <see cref="LiveExpectedTimeline" /> on its own, without a matcher: what one small
///     arrangement becomes as expected sounds, and how a leveled build picks its levels per
///     phrase. The matcher-level behaviour on top (stats, cursor, reload carry-over) stays
///     in the <c>LiveNoteMatcher*</c> tests.
/// </summary>
public sealed class LiveExpectedTimelineTests
{
    // 120 BPM => 500 ms / beat.
    private static List<BeatMarker> Beats(int count = 16, double bpm = 120)
    {
        var ms = 60000.0 / bpm;
        return [.. Enumerable.Range(0, count).Select(i => new BeatMarker { Time = i * ms, Bpm = bpm })];
    }

    /// <summary>One level, written OUT of time order: a bent A-string note at beat 3, a
    /// palm-muted low-E slide at beat 1, an ignored note at beat 2, a G5 power chord with
    /// its own notes at beat 4, and the same G5 named only by its template at beat 5.</summary>
    private static Arrangement SmallArrangement()
    {
        var arr = new Arrangement { ArrangementType = ArrangementType.Lead };
        arr.ChordTemplates.Add(new ChordTemplate
        {
            Id = 7,
            Name = "G5",
            Frets = new Dictionary<int, int> { [0] = 3, [1] = 5 }
        });

        var level = new ChartLevel();
        var bent = new GuitarNote { Position = new FractionalPosition(3), StringIndex = 1, Fret = 7 };
        bent.BendValues.Add(new BendValue(new FractionalPosition(3), 1.5));
        level.Notes.Add(bent);
        level.Notes.Add(new GuitarNote
        {
            Position = new FractionalPosition(1),
            StringIndex = 0,
            Fret = 2,
            SlideTo = 5,
            Mute = MuteType.Palm
        });
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(2), StringIndex = 0, Fret = 3, Ignore = true });
        var ownNotes = new Chord { Position = new FractionalPosition(4), TemplateId = 7 };
        ownNotes.ChordNotes.Add(new ChordNote { StringIndex = 0, Fret = 3 });
        ownNotes.ChordNotes.Add(new ChordNote { StringIndex = 1, Fret = 5 });
        level.Chords.Add(ownNotes);
        level.Chords.Add(new Chord { Position = new FractionalPosition(5), TemplateId = 7 });
        arr.Levels.Add(level);
        return arr;
    }

    [Fact]
    public void A_level_builds_into_time_ordered_expected_sounds()
    {
        var arr = SmallArrangement();
        var expected = new List<ExpectedSound>();

        new LiveExpectedTimeline().Build(expected, arr, arr.Levels[0], Beats(), transposeSemitones: 0);

        // The ignored note is not an expected sound; the rest come back sorted by time.
        Assert.Equal([500.0, 1500.0, 2000.0, 2500.0], expected.Select(s => s.TimeMs));

        var slide = expected[0];
        Assert.Equal([42], slide.MidiNotes); // E2 + 2
        Assert.Equal(45, slide.SlideToMidi); // E2 + 5
        Assert.True(slide.PalmMute);
        Assert.False(slide.IsChord);
        Assert.Equal(0, slide.StringIndex);
        Assert.Equal(1, slide.StringMask);

        var bent = expected[1];
        Assert.Equal([52], bent.MidiNotes); // A2 + 7
        Assert.Equal(2, bent.MaxBendSemis); // 1.5 rounds up
        Assert.Equal(1 << 1, bent.StringMask);

        // A chord's own notes and the same shape read from its template build the same sound.
        foreach (var chord in expected.Skip(2))
        {
            Assert.True(chord.IsChord);
            Assert.Equal([43, 50], chord.MidiNotes);
            Assert.Equal(0b11, chord.StringMask);
            Assert.Equal(0, chord.StringIndex);
            Assert.Equal(3, chord.Fret);
        }

        // A whole-song build belongs to no phrase iteration.
        Assert.All(expected, s => Assert.Equal(-1, s.PhraseIterationIndex));
        Assert.All(expected, s => Assert.Equal(0, s.LevelIndex));
    }

    [Fact]
    public void A_build_replaces_what_the_list_held_and_carries_the_transpose()
    {
        var arr = SmallArrangement();
        var timeline = new LiveExpectedTimeline();
        var expected = new List<ExpectedSound>();

        timeline.Build(expected, arr, arr.Levels[0], Beats(), transposeSemitones: 0);
        timeline.Build(expected, arr, arr.Levels[0], Beats(), transposeSemitones: -2);

        Assert.Equal(4, expected.Count);
        Assert.Equal([40], expected[0].MidiNotes);
        Assert.Equal(43, expected[0].SlideToMidi);
        Assert.Equal([41, 48], expected[2].MidiNotes);
        Assert.Equal([41, 48], expected[3].MidiNotes);
    }

    /// <summary>Two phrases; the second allows only level 0. The selector asks for level 1
    /// everywhere, so the intro plays level 1 and the verse is clamped to level 0.</summary>
    [Fact]
    public void A_leveled_build_picks_each_phrase_level_clamped_to_its_max_difficulty()
    {
        var arr = new Arrangement { ArrangementType = ArrangementType.Lead };
        for (var lvl = 0; lvl < 2; lvl++)
        {
            var level = new ChartLevel { DifficultyIndex = lvl };
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(1), Fret = 1 + 2 * lvl });
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(5), Fret = 1 }); // the verse stops at level 0
            arr.Levels.Add(level);
        }

        arr.Phrases.Add("intro");
        arr.Phrases.Add("verse");
        arr.PhraseInfos["verse"] = new PhraseInfo(maxDifficulty: 0, solo: false);
        arr.PhraseIterations.Add(new PhraseIteration(new FractionalPosition(4), 1));
        arr.PhraseIterations.Add(new PhraseIteration(new FractionalPosition(0), 0));

        var spans = LiveExpectedTimeline.BuildPhraseSpans(arr, Beats());
        Assert.Equal(["intro", "verse"], spans.Select(s => s.PhraseName));
        Assert.Equal(2000, spans[0].EndMs);
        Assert.Equal(double.PositiveInfinity, spans[1].EndMs);
        Assert.Equal(1, spans[0].MaxDifficulty); // no metadata = fully leveled
        Assert.Equal(0, spans[1].MaxDifficulty);

        var expected = new List<ExpectedSound>();
        new LiveExpectedTimeline().Build(expected, arr, Beats(), _ => 1, transposeSemitones: 0);

        Assert.Equal(2, expected.Count);
        Assert.Equal((500.0, 1, 0, 43), (expected[0].TimeMs, expected[0].LevelIndex,
            expected[0].PhraseIterationIndex, expected[0].MidiNotes[0]));
        Assert.Equal((2500.0, 0, 1, 41), (expected[1].TimeMs, expected[1].LevelIndex,
            expected[1].PhraseIterationIndex, expected[1].MidiNotes[0]));
    }

    /// <summary>The stored maxima are all 0. The content decides, per phrase name as the
    /// export ships it, and a phrase whose upper levels are copies or empty stays where it is.</summary>
    [Fact]
    public void A_phrase_span_reaches_the_content_above_a_stored_maximum_of_zero()
    {
        var arr = new Arrangement { ArrangementType = ArrangementType.Lead };
        for (var lvl = 0; lvl < 27; lvl++)
        {
            var level = new ChartLevel { DifficultyIndex = lvl };
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(2), Fret = 1 + Math.Min(lvl, 5) });
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(4), Fret = 1 + Math.Min(lvl, 20) });
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(6), Fret = 1 + Math.Min(lvl, 12) });
            if (lvl <= 5) level.Notes.Add(new GuitarNote { Position = new FractionalPosition(8), Fret = 1 + lvl });
            // A hand position for what follows the outro: no sound of the outro's own.
            if (lvl == 26) level.Anchors.Add(new FretAnchor(new FractionalPosition(9), 7));
            arr.Levels.Add(level);
        }

        foreach (var (name, max) in new[] { ("COUNT", 0), ("verse", 5), ("chorus", 0), ("outro", 5), ("END", 0) })
        {
            arr.Phrases.Add(name);
            arr.PhraseInfos[name] = new PhraseInfo(max, false);
        }

        foreach (var (beat, id) in new[] { (0, 0), (2, 1), (4, 2), (6, 2), (8, 3), (10, 4) })
            arr.PhraseIterations.Add(new PhraseIteration(new FractionalPosition(beat), id));

        var spans = LiveExpectedTimeline.BuildPhraseSpans(arr, Beats());

        Assert.Equal([0, 5, 20, 20, 5, 0], spans.Select(s => s.MaxDifficulty));
    }

    /// <summary>The full chart on level 0 with a leftover sparse ladder above: the span stays at the
    /// full level 0, or reaches the top level when that one is full again.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 26)]
    public void A_span_is_never_raised_to_a_level_with_fewer_sounds(bool fullTop, int expected)
    {
        var arr = new Arrangement { ArrangementType = ArrangementType.Lead };
        for (var lvl = 0; lvl < (fullTop ? 27 : 26); lvl++)
        {
            var level = new ChartLevel { DifficultyIndex = lvl };
            var count = lvl is 0 or 26 ? 8 : lvl < 19 ? 1 + lvl / 4 : 0;
            for (var i = 0; i < count; i++)
                level.Notes.Add(new GuitarNote { Position = new FractionalPosition(i), Fret = 5 });
            arr.Levels.Add(level);
        }

        arr.Phrases.Add("verse");
        arr.PhraseInfos["verse"] = new PhraseInfo(0, false);
        arr.PhraseIterations.Add(new PhraseIteration(new FractionalPosition(0), 0));

        Assert.Equal(expected, Assert.Single(LiveExpectedTimeline.BuildPhraseSpans(arr, Beats())).MaxDifficulty);
    }

    /// <summary>A span's maximum is an index into the levels, whatever numbers they carry.</summary>
    [Fact]
    public void A_raised_maximum_is_the_index_of_the_level()
    {
        var arr = new Arrangement { ArrangementType = ArrangementType.Lead };
        foreach (var (difficulty, fret) in new[] { (0, 1), (5, 3), (10, 3) })
        {
            var level = new ChartLevel { DifficultyIndex = difficulty };
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(1), Fret = fret });
            arr.Levels.Add(level);
        }

        arr.Phrases.Add("verse");
        arr.PhraseInfos["verse"] = new PhraseInfo(0, false);
        arr.PhraseIterations.Add(new PhraseIteration(new FractionalPosition(0), 0));

        Assert.Equal(1, Assert.Single(LiveExpectedTimeline.BuildPhraseSpans(arr, Beats())).MaxDifficulty);
    }

    [Fact]
    public void An_arrangement_without_levels_builds_nothing()
    {
        var expected = new List<ExpectedSound> { new() { TimeMs = 1 } };

        new LiveExpectedTimeline().Build(expected, new Arrangement(), Beats(), _ => 0, transposeSemitones: 0);

        Assert.Empty(expected);
    }

    [Fact]
    public void WithoutPhrases_UsesTheGreatestDifficultyAndItsStorageIndex()
    {
        var arrangement = SmallArrangement();
        arrangement.Levels[0].DifficultyIndex = 10;
        var reduced = new ChartLevel { DifficultyIndex = 0 };
        reduced.Notes.Add(new GuitarNote { Position = new FractionalPosition(6), Fret = 12 });
        arrangement.Levels.Add(reduced);
        var expected = new List<ExpectedSound>();
        var timeline = new LiveExpectedTimeline();

        timeline.Build(expected, arrangement, Beats(), _ => 1, transposeSemitones: -2);

        Assert.Equal([500.0, 1500.0, 2000.0, 2500.0], expected.Select(s => s.TimeMs));
        Assert.Equal([40], expected[0].MidiNotes);
        Assert.All(expected, s => Assert.Equal(0, s.LevelIndex));
        Assert.All(expected, s => Assert.Equal(-1, s.PhraseIterationIndex));

        arrangement.Levels.Move(0, 1);
        timeline.Build(expected, arrangement, Beats(), _ => 0, transposeSemitones: -2);

        Assert.Equal(4, expected.Count);
        Assert.Equal([40], expected[0].MidiNotes);
        Assert.All(expected, s => Assert.Equal(1, s.LevelIndex));
    }
}
