using DotCharter.Services.Editing.Validation.Rules;
using DotCharter.Tests.Services.Editing.HandShapes;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     D90/D91 (<see cref="SustainSpacingRule" />): a sustain ending closer to the next note than the
///     minimum note distance, a note sustain under 5 ms, and the D15/D90/D91 fixes (<see cref="ChartSpacingFix" />).
///     The grid is 120 BPM 4/4, one beat 500 ms, so the default setting (1/64 measure) is 1/16 beat.
/// </summary>
public sealed class SustainSpacingRuleTests
{
    private static List<BeatMarker> Beats(int denominator = 4) =>
        [.. Enumerable.Range(0, 32).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120, NoteDenominator = denominator })];

    private static FractionalPosition At(int numerator, int denominator) => new(0, new Fraction(numerator, denominator));

    private static GuitarNote Note(FractionalPosition position, FractionalPosition sustain, int stringIndex = 1,
        bool linkNext = false) =>
        new() { Position = position, StringIndex = stringIndex, Fret = 5, Sustain = sustain, LinkNext = linkNext };

    private static List<ArrangementIssue> Run(Arrangement arr, List<BeatMarker>? beats = null)
    {
        var issues = new List<ArrangementIssue>();
        new SustainSpacingRule().Validate(ArrangementValidationContext.Build(arr, beats ?? Beats(), null), issues);
        return issues;
    }

    /// <summary>A sustained note at beat 0 and a plain note on another string at beat 1.</summary>
    private static (Arrangement Arr, GuitarNote Held) HeldThenNext(FractionalPosition sustain)
    {
        var arr = ChordHandShapePlannerTests.Arr();
        var held = Note(At(0, 1), sustain);
        arr.Levels[0].Notes.Add(held);
        arr.Levels[0].Notes.Add(Note(At(1, 1), FractionalPosition.Zero, stringIndex: 3));
        return (arr, held);
    }

    [Fact]
    public void TheCodesAreD90AndD91_WarningsThatRunByDefault()
    {
        Assert.Equal("D90", ArrangementIssueType.SustainTooCloseToNext.GetCode());
        Assert.Equal("D91", ArrangementIssueType.SustainUnderFiveMs.GetCode());
        Assert.Equal(ArrangementIssueSeverity.Warning, ArrangementIssueType.SustainTooCloseToNext.GetSeverity());
        Assert.Equal(ArrangementIssueSeverity.Warning, ArrangementIssueType.SustainUnderFiveMs.GetSeverity());
        var issues = new ArrangementValidationService(new FakeAppLogger()).Validate(HeldThenNext(At(31, 32)).Arr, Beats(), null);
        Assert.Contains(issues, i => i.Type == ArrangementIssueType.SustainTooCloseToNext);
    }

    /// <summary>The gap is the minimum note distance setting alone: 1/16 beat by default, with no
    /// 32nd-note floor, and the message names the setting.</summary>
    [Theory]
    [InlineData(32, true)]
    [InlineData(31, true)]
    [InlineData(30, false)]
    [InlineData(16, false)]
    public void ASustainNeedsTheMinimumNoteDistanceBeforeTheNextNote(int thirtySeconds, bool warns)
    {
        var issues = Run(HeldThenNext(At(thirtySeconds, 32)).Arr);

        if (!warns)
        {
            Assert.Empty(issues);
        }
        else
        {
            Assert.Contains("at least 1/64 measure earlier (your minimum note distance setting)",
                Assert.Single(issues, i => i.Type == ArrangementIssueType.SustainTooCloseToNext).Message);
        }
    }

    /// <summary>A Guitar Pro strum keeps a strike sustain of min(1/4 beat, half its written length):
    /// eighth and sixteenth strums leave the gap, a 32nd strum keeps exactly the gap.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    public void StrumsWithTheirStrikeSustain_AreNeverReported(int perBeat)
    {
        var arr = ChordHandShapePlannerTests.Arr();
        var strike = FractionalPosition.Min(At(1, 4), At(1, perBeat * 2));
        for (var i = 0; i < perBeat * 2; i++)
        {
            var chord = new Chord { Position = At(i, perBeat) };
            chord.ChordNotes.Add(new ChordNote { StringIndex = 0, Fret = 3, Sustain = strike });
            chord.ChordNotes.Add(new ChordNote { StringIndex = 1, Fret = 5, Sustain = strike });
            arr.Levels[0].Chords.Add(chord);
        }

        Assert.Empty(Run(arr));
    }

    /// <summary>Triplets: a sustain 1/32 beat short of the next triplet is reported and trimmed to
    /// leave exactly 1/16 beat, one undo step, after which nothing is reported.</summary>
    [Fact]
    public void ATripletSustain_IsTrimmedToLeaveTheMinimumNoteDistance_AndTheTrimUndoes()
    {
        var arr = ChordHandShapePlannerTests.Arr();
        var level = arr.Levels[0];
        var notes = new[] { Note(At(0, 3), At(29, 96)), Note(At(1, 3), At(29, 96), 2), Note(At(2, 3), FractionalPosition.Zero) };
        foreach (var note in notes) level.Notes.Add(note);
        var findings = Run(arr);
        Assert.Equal(2, findings.Count);

        var fix = ChartSpacingFix.For(level, findings[0], Beats())!;
        fix.Execute();
        Assert.Equal(At(13, 48), notes[0].Sustain);
        fix.Undo();
        Assert.Equal(At(29, 96), notes[0].Sustain);

        foreach (var finding in findings) ChartSpacingFix.For(level, finding, Beats())!.Execute();
        Assert.Empty(Run(arr));
    }

    [Fact]
    public void AChordSustain_IsTrimmedOnEveryNote()
    {
        var arr = ChordHandShapePlannerTests.Arr();
        var chord = ChordHandShapePlannerTests.Chord(0, 0, (0, 3), (1, 5));
        chord.ChordNotes[0].Sustain = At(31, 32);
        chord.ChordNotes[1].Sustain = At(1, 2);
        arr.Levels[0].Chords.Add(chord);
        arr.Levels[0].Notes.Add(Note(At(1, 1), FractionalPosition.Zero, stringIndex: 3));

        ChartSpacingFix.For(arr.Levels[0], Assert.Single(Run(arr)), Beats())!.Execute();

        Assert.Equal([At(15, 16), At(1, 2)], arr.Levels[0].Chords[0].ChordNotes.Select(n => n.Sustain));
    }

    [Fact]
    public void ALinkedNote_IsNotReported()
    {
        var arr = ChordHandShapePlannerTests.Arr();
        arr.Levels[0].Notes.Add(Note(At(0, 1), At(31, 32), linkNext: true));
        arr.Levels[0].Notes.Add(Note(At(1, 1), FractionalPosition.Zero));

        Assert.Empty(Run(arr));
    }

    /// <summary>A slide's sustain is the slide's length, so it is not reported.</summary>
    [Fact]
    public void ASlide_IsNotReported()
    {
        var (arr, held) = HeldThenNext(At(31, 32));
        held.UnpitchedSlide = true;

        Assert.Empty(Run(arr));
    }

    /// <summary>At 120 BPM 1/128 beat is 3.9 ms (a leftover), 1/64 beat 7.8 ms (kept).</summary>
    [Theory]
    [InlineData(128, true)]
    [InlineData(64, false)]
    public void ASustainUnder5Ms_IsReportedAndRemoved(int denominator, bool warns)
    {
        var (arr, held) = HeldThenNext(At(1, denominator));
        var issues = Run(arr);
        if (!warns)
        {
            Assert.Empty(issues);
            return;
        }

        var finding = Assert.Single(issues);
        Assert.Equal(ArrangementIssueType.SustainUnderFiveMs, finding.Type);
        Assert.True(IssueFixViewModel.CanOffer(FixedChordNamingPolicy.Default, finding, arr, arr.Levels[0], Beats()));
        IssueFixViewModel.DefaultFix(FixedChordNamingPolicy.Default, finding, arr, arr.Levels[0], Beats())!.Execute();
        Assert.Equal(FractionalPosition.Zero, held.Sustain);
    }

    /// <summary>D15's fix ends a shape that stops 1/32 beat short of the next chord the minimum
    /// note distance (1/16 beat) before it.</summary>
    [Fact]
    public void AHandShapeGapFinding_IsTrimmedToTheMinimumNoteDistance()
    {
        var arr = ChordHandShapePlannerTests.Arr();
        var level = arr.Levels[0];
        level.Chords.Add(ChordHandShapePlannerTests.Chord(0, 0, (0, 3), (1, 5)));
        level.Chords.Add(ChordHandShapePlannerTests.Chord(2, 0, (0, 5), (1, 7)));
        level.HandShapes.Add(new HandShape { Position = At(0, 1), EndPosition = At(63, 32) });
        level.HandShapes.Add(new HandShape { Position = At(2, 1), EndPosition = At(3, 1) });
        var issues = new List<ArrangementIssue>();
        new HandShapeGapRule().Validate(ArrangementValidationContext.Build(arr, Beats(), null), issues);

        IssueFixViewModel.DefaultFix(FixedChordNamingPolicy.Default, Assert.Single(issues), arr, level, Beats())!.Execute();

        Assert.Equal(At(31, 16), level.HandShapes[0].EndPosition);
    }
}
