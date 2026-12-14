using System.Text.Json;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Sync;
using DotCharter.Services.Editing.ChordShapes;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1383: a copy of edits can pick which kinds of edit travel (techniques, fingerings, hand shapes, FHP anchors, any
///     combination) and over which measures. A 30-measure song: Lead and Rhythm play the same notes and chords, Lead has
///     accents, fingers, its own grip fingering, an anchor on every bar line and a hand shape in every measure; Rhythm has
///     none of that.
/// </summary>
public sealed class CopyEditsSelectionTests
{
    private const int Measures = 30;

    private sealed class Song
    {
        public Song()
        {
            for (var beat = 0; beat <= Measures * 4; beat++)
                Project.Beats.Add(new BeatMarker { Time = beat * 500.0, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4 });

            var lead = new Arrangement { Name = "Lead", Tuning = ["E", "A", "D", "G", "B", "e"] };
            lead.ChordTemplates.Add(new ChordTemplate
            {
                Id = 0, Name = "C5", Frets = new() { [1] = 3, [2] = 5, [3] = 5 }, Fingers = new() { [1] = 1, [2] = 3, [3] = 4 }
            });
            var level = new ChartLevel();
            for (var m = 0; m < Measures; m++)
            {
                var bar = 4 * m;
                level.Notes.Add(new GuitarNote { Position = At(bar), StringIndex = 2, Fret = 5, Accent = true, LeftHandFinger = 1 });
                level.Notes.Add(new GuitarNote { Position = At(bar + 1), StringIndex = 2, Fret = 7, Accent = true, LeftHandFinger = 3 });
                var chord = new Chord { Position = At(bar + 2), TemplateId = 0 };
                foreach (var (s, f) in lead.ChordTemplates[0].Frets) chord.ChordNotes.Add(new ChordNote { StringIndex = s, Fret = f });
                level.Chords.Add(chord);
                level.HandShapes.Add(new HandShape { Position = At(bar + 2), EndPosition = At(bar + 3), TemplateId = 0 });
                level.Anchors.Add(new FretAnchor(At(bar), 3 + m % 2, 4));
            }

            lead.Levels.Add(level);
            Project.Arrangements.Add(lead);

            var rhythm = ChartProjectCloner.CloneArrangement(lead);
            rhythm.Name = "Rhythm";
            // The same grip, fingered differently: copying fingerings mints Lead's fingering in Rhythm.
            rhythm.ChordTemplates[0].Fingers = new() { [1] = 1, [2] = 2, [3] = 3 };
            var target = rhythm.Levels[0];
            target.Anchors.Clear();
            target.HandShapes.Clear();
            foreach (var note in target.Notes)
            {
                note.Accent = false;
                note.LeftHandFinger = -1;
            }

            Project.Arrangements.Add(rhythm);
        }

        public ChartProject Project { get; } = new();
        public Arrangement Lead => Project.Arrangements[0];
        public Arrangement Rhythm => Project.Arrangements[1];

        public CopyEditsStep Step(ArrangementSyncFeatures? features = null, int? from = null, int? to = null) =>
            new(new ChartArrangementTarget(0, "Lead"), new ChartArrangementTarget(1, "Rhythm"), features, from, to);

        /// <summary>Plans and runs the steps, as Apply does.</summary>
        public ChartOperationPlan? Run(CopyEditsStep step, out ChartProposalRejection? rejection)
        {
            var plan = ChartOperationRegistry.Default.Plan(Project, [step], out rejection);
            plan?.Action.Execute();
            return plan;
        }
    }

    private static FractionalPosition At(int beat) => new(beat);

    // The first beat of a 1-based measure.
    private static int Bar(int measure) => 4 * (measure - 1);

    private static ChartLevel Hardest(Arrangement a) => ChartLevels.Hardest(a)!;

    private static List<int> AnchorBars(Arrangement a) => [.. Hardest(a).Anchors.Select(x => x.Position.BeatId / 4 + 1).Order()];

    private static List<int> ShapeBars(Arrangement a) => [.. Hardest(a).HandShapes.Select(x => x.Position.BeatId / 4 + 1).Order()];

    private static List<int> AccentBars(Arrangement a) =>
        [.. Hardest(a).Notes.Where(n => n.Accent).Select(n => n.Position.BeatId / 4 + 1).Distinct().Order()];

    private static List<int> FingerBars(Arrangement a) =>
        [.. Hardest(a).Notes.Where(n => n.LeftHandFinger >= 0).Select(n => n.Position.BeatId / 4 + 1).Distinct().Order()];

    private static bool GripsChanged(Arrangement a) => Hardest(a).Chords.Any(c => c.TemplateId != 0);

    [Fact]
    public void OnlyAnchors_OverMeasures10To20_LeavesHandShapesAndTheRestOfTheSongAlone()
    {
        var song = new Song();

        var plan = song.Run(song.Step(ArrangementSyncFeatures.Anchors, 10, 20), out var rejection);

        Assert.True(plan is not null, rejection?.Reason);
        Assert.Equal(Enumerable.Range(10, 11).ToList(), AnchorBars(song.Rhythm));
        Assert.All(Hardest(song.Rhythm).Anchors, a => Assert.Equal(3 + (a.Position.BeatId / 4) % 2, a.Fret));
        Assert.Empty(Hardest(song.Rhythm).HandShapes);
        Assert.Empty(AccentBars(song.Rhythm));
        Assert.Empty(FingerBars(song.Rhythm));
        Assert.False(GripsChanged(song.Rhythm));
        Assert.Single(song.Rhythm.ChordTemplates);
    }

    [Theory]
    [InlineData(ArrangementSyncFeatures.Techniques)]
    [InlineData(ArrangementSyncFeatures.Fingerings)]
    [InlineData(ArrangementSyncFeatures.HandShapes)]
    [InlineData(ArrangementSyncFeatures.Anchors)]
    public void EachKindOfEdit_Alone_CopiesOnlyThatKind(ArrangementSyncFeatures feature)
    {
        var song = new Song();
        var all = Enumerable.Range(1, Measures).ToList();

        var plan = song.Run(song.Step(feature), out var rejection);

        Assert.True(plan is not null, rejection?.Reason);
        Assert.Equal(feature == ArrangementSyncFeatures.Techniques ? all : [], AccentBars(song.Rhythm));
        Assert.Equal(feature == ArrangementSyncFeatures.Fingerings ? all : [], FingerBars(song.Rhythm));
        Assert.Equal(feature == ArrangementSyncFeatures.Fingerings, GripsChanged(song.Rhythm));
        Assert.Equal(feature == ArrangementSyncFeatures.HandShapes ? all : [], ShapeBars(song.Rhythm));
        Assert.Equal(feature == ArrangementSyncFeatures.Anchors ? all : [], AnchorBars(song.Rhythm));
    }

    [Fact]
    public void ByDefault_EverythingIsCopiedOverTheWholeSong_AsBefore()
    {
        var song = new Song();
        var expected = ChartProjectCloner.Clone(song.Project, retainIdentities: false);
        ArrangementSoundSync.Apply(expected.Arrangements[0], expected.Arrangements[1]);

        var plan = song.Run(song.Step(), out var rejection);

        Assert.True(plan is not null, rejection?.Reason);
        var all = Enumerable.Range(1, Measures).ToList();
        Assert.All(new[] { AccentBars(song.Rhythm), FingerBars(song.Rhythm), ShapeBars(song.Rhythm), AnchorBars(song.Rhythm) },
            bars => Assert.Equal(all, bars));
        Assert.True(GripsChanged(song.Rhythm));
        Assert.Equal(AnchorBars(expected.Arrangements[1]), AnchorBars(song.Rhythm));
        Assert.Equal(
            Hardest(expected.Arrangements[1]).Chords.Select(c => c.TemplateId),
            Hardest(song.Rhythm).Chords.Select(c => c.TemplateId));
    }

    [Fact]
    public void ARange_CopiesTechniquesFingeringsAndHandShapesOnlyInsideIt()
    {
        var song = new Song();

        var plan = song.Run(song.Step(from: 10, to: 20), out var rejection);

        Assert.True(plan is not null, rejection?.Reason);
        var inside = Enumerable.Range(10, 11).ToList();
        Assert.All(new[] { AccentBars(song.Rhythm), FingerBars(song.Rhythm), ShapeBars(song.Rhythm), AnchorBars(song.Rhythm) },
            bars => Assert.Equal(inside, bars));
        Assert.All(Hardest(song.Rhythm).Chords, c => Assert.Equal(c.Position.BeatId is >= 36 and < 80, c.TemplateId != 0));
    }

    [Fact]
    public void AHandShapeThatWouldReplaceABarAcrossTheRangeEdge_StaysBehind()
    {
        var song = new Song();
        // Rhythm's own bar runs from measure 20 into 21; Lead's bar in measure 20 would replace it, which would change
        // measure 21, so that one stays behind and the bar in 21 stays as it is.
        var own = new HandShape { Position = At(Bar(20) + 2), EndPosition = At(Bar(21) + 1), TemplateId = 0 };
        Hardest(song.Rhythm).HandShapes.Add(own);

        var summary = ArrangementSoundSync.Apply(song.Lead, song.Rhythm, new ArrangementSyncOptions(
            ArrangementSyncFeatures.HandShapes, At(Bar(10)), At(Bar(21))));

        Assert.Equal(10, summary.HandShapes);
        Assert.Contains(own, Hardest(song.Rhythm).HandShapes);
        Assert.Equal(Enumerable.Range(10, 11).ToList(), ShapeBars(song.Rhythm));
    }

    [Fact]
    public void NoKindOfEdit_OrMeasuresOutsideTheSong_AreRefused()
    {
        var song = new Song();

        Assert.Null(song.Run(song.Step(ArrangementSyncFeatures.None), out var none));
        Assert.Equal(Codes.StepFailed, none!.Code);
        Assert.Null(song.Run(song.Step(from: 20, to: 10), out var backwards));
        Assert.Equal(Codes.StepFailed, backwards!.Code);
        // The closing bar line after the last measure starts one more (empty) measure.
        Assert.Null(song.Run(song.Step(from: 1, to: Measures + 2), out var beyond));
        Assert.Contains($"are not in 1 to {Measures + 1}", beyond!.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void ARange_HasAFootprintOnBothArrangements_SoAnEditOutsideItKeepsTheProposalFresh()
    {
        var song = new Song();
        Assert.Null(ChartOperationFootprint.Of(song.Project, [song.Step()]));

        var footprint = ChartOperationFootprint.Of(song.Project, [song.Step(ArrangementSyncFeatures.Anchors, 10, 20)]);

        Assert.NotNull(footprint);
        Assert.Equal(new[] { 1, 0 }, footprint!.Spans.Select(s => s.Arrangement.Index));
        Assert.All(footprint.Spans, s => Assert.Equal((At(Bar(10)), At(Bar(21))), (s.Start, s.End)));
        Hardest(song.Rhythm).Anchors.Add(new FretAnchor(At(Bar(25)), 7, 4));
        Hardest(song.Lead).Notes.First(n => n.Position == At(Bar(2))).Accent = false;
        Assert.True(footprint.StillMatches(song.Project));
        Hardest(song.Lead).Anchors.First(a => a.Position == At(Bar(15))).Fret = 9;
        Assert.False(footprint.StillMatches(song.Project));
    }

    // Rhythm gets a phrase every five measures (1, 6, 11, ...) and four levels made from its hardest one.
    private static void GiveRhythmPhrasesAndLevels(Song song)
    {
        song.Rhythm.Phrases.Add("riff");
        for (var m = 1; m <= Measures; m += 5) song.Rhythm.PhraseIterations.Add(new PhraseIteration(At(Bar(m)), 0));
        Assert.True(new LevelGenerationService(FixedChordNamingPolicy.Default).TryGenerate(song.Rhythm, 4, song.Project.Beats));
    }

    // Everything on Rhythm's easier levels outside [start, end), as text.
    private static List<string> EasierLevelsOutside(Arrangement a, FractionalPosition start, FractionalPosition end)
    {
        bool Out(FractionalPosition p) => p < start || p >= end;
        return
        [
            .. a.Levels.Where(l => !ReferenceEquals(l, Hardest(a))).Select(l => string.Join("|",
                JsonSerializer.Serialize(l.Notes.Where(n => Out(n.Position))),
                JsonSerializer.Serialize(l.Chords.Where(c => Out(c.Position))),
                JsonSerializer.Serialize(l.Anchors.Where(x => Out(x.Position))),
                JsonSerializer.Serialize(l.HandShapes.Where(h => Out(h.Position))),
                JsonSerializer.Serialize(l.FretHandMutes.Where(f => Out(f.Position)))))
        ];
    }

    [Fact]
    public void ARange_RebuildsTheEasierLevelsOnlyInThePhrasesItTouches()
    {
        var song = new Song();
        GiveRhythmPhrasesAndLevels(song);
        // Measures 12 to 14 lie in the phrase of measures 11 to 15.
        var (start, end) = (At(Bar(11)), At(Bar(16)));
        // The charter's own work on the easier levels elsewhere, which making them again from the hardest one would undo.
        song.Rhythm.Levels[0].HandShapes.Add(new HandShape { Position = At(Bar(25)), EndPosition = At(Bar(25) + 1), TemplateId = 0 });
        song.Rhythm.Levels[1].Notes.First(n => n.Position == At(Bar(2))).Fret = 6;
        var before = EasierLevelsOutside(song.Rhythm, start, end);

        var plan = song.Run(song.Step(from: 12, to: 14), out var rejection);

        Assert.True(plan is not null, rejection?.Reason);
        Assert.Equal(4, song.Rhythm.Levels.Count);
        Assert.Equal(before, EasierLevelsOutside(song.Rhythm, start, end));
        // Inside that phrase the easier levels were made again: they carry the copied anchors.
        Assert.All(song.Rhythm.Levels, l => Assert.Equal(new[] { 12, 13, 14 }, l.Anchors.Select(x => x.Position.BeatId / 4 + 1).Order()));
    }

    [Fact]
    public void ARange_FootprintCoversThePhrasesWhoseEasierLevelsAreMadeAgain()
    {
        var song = new Song();
        GiveRhythmPhrasesAndLevels(song);

        var footprint = ChartOperationFootprint.Of(song.Project, [song.Step(from: 12, to: 14)]);

        Assert.NotNull(footprint);
        Assert.Equal((At(Bar(11)), At(Bar(16))), (footprint!.Spans[0].Start, footprint.Spans[0].End));
        Assert.Equal((At(Bar(12)), At(Bar(15))), (footprint.Spans[1].Start, footprint.Spans[1].End));
        song.Rhythm.Levels[0].Notes.First(n => n.Position == At(Bar(11))).Fret = 9;
        Assert.False(footprint.StillMatches(song.Project));
    }
}
