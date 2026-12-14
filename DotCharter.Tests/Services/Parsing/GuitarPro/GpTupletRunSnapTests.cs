using DotCharter.Services.Editing.Validation.Rules;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Tests.Services.Editing.HandShapes;

namespace DotCharter.Tests.Services.Parsing.GuitarPro;

/// <summary>
///     A Guitar Pro tuplet run (5 notes over 3 beats) that sits a few ms off the grid is snapped when the import
///     finishes, so the chart opens without a D40 or D41 per note; a run written further off stays as written.
/// </summary>
public sealed class GpTupletRunSnapTests
{
    private static (GpImportResult Result, List<GuitarNote> Notes) Import(double bpm)
    {
        var result = new GpImportResult();
        for (var i = 0; i < 16; i++) result.Metadata.Bars.Add(new GpBarInfo());
        result.Metadata.TempoPoints.Add(new GpTempoPoint { BarIndex = 0, Bpm = bpm });
        var arrangement = ChordHandShapePlannerTests.Arr();
        var notes = Enumerable.Range(0, 5).Select(k => new GuitarNote
        {
            Position = new FractionalPosition(4) + new FractionalPosition(0, new Fraction(3 * k, 5)), StringIndex = 1, Fret = 5
        }).ToList();
        foreach (var note in notes) arrangement.Levels[0].Notes.Add(note);
        result.Arrangements.Add(arrangement);
        return (result, notes);
    }

    private static int Findings(GpImportResult result)
    {
        var beats = GpBeatMapBuilder.Build(result.Metadata, GpBeatMapBuilder.InitialBpm(result.Metadata, 120), 0);
        var issues = new List<ArrangementIssue>();
        new OffGridRule().Validate(ArrangementValidationContext.Build(result.Arrangements[0], beats, null), issues);
        return issues.Count;
    }

    [Fact]
    public void ARunThatLandsWithinAFewMs_IsOnTheGridAfterImport()
    {
        var (result, notes) = Import(300);
        Assert.Equal(4, Findings(result));

        GpPostProcessor.FinishHandShapes(result);

        Assert.Equal(0, Findings(result));
        Assert.Equal(new FractionalPosition(4), notes[0].Position);
    }

    [Fact]
    public void ARunWrittenFurtherOff_StaysAsWritten()
    {
        var (result, notes) = Import(120);
        var written = notes.Select(n => n.Position).ToList();

        GpPostProcessor.FinishHandShapes(result);

        Assert.Equal(written, notes.Select(n => n.Position));
        Assert.Equal(4, Findings(result));
    }
}
