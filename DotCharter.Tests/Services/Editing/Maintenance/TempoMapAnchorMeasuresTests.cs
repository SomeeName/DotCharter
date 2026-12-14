using DotCharter.Presentation;
using DotCharter.Services.Editing;

namespace DotCharter.Tests.Services.Editing.Maintenance;

/// <summary>
///     #1519: Tempo map ▸ Anchor every measure and Tempo map ▸ Remove all anchors. Both change only the anchor flags, are
///     one undo step and say in the status bar how many beats changed. The harness grid is 32 beats at 120 BPM in 4/4,
///     so 8 measures.
/// </summary>
public sealed class TempoMapAnchorMeasuresTests
{
    private CommandResult? _last;

    /// <summary>The status line the last command's result reads as (#1667: the caller shows it).</summary>
    private string StatusText() => CommandResultText.Format(_last!, FakeLocalization.English());

    private static ChartPowerToolsTests.Harness Harness()
    {
        var h = new ChartPowerToolsTests.Harness();
        var beats = h.State.ActiveProject!.Beats;
        // A hand-mapped bar: uneven spacing and its own tempo, so a beat that moved or re-priced would show.
        beats[5].Time = 2400;
        beats[5].Bpm = 110;
        beats[6].IsAnchor = true; // a mid-measure anchor
        beats[8].IsAnchor = true; // a bar line that already is one
        return h;
    }

    private static List<(double Time, double Bpm)> Grid(ChartPowerToolsTests.Harness h) =>
        h.State.ActiveProject!.Beats.Select(b => (b.Time, b.Bpm)).ToList();

    private static List<int> Anchors(ChartPowerToolsTests.Harness h) =>
        h.State.ActiveProject!.Beats.Select((b, i) => (b, i)).Where(x => x.b.IsAnchor).Select(x => x.i).ToList();

    [Fact]
    public void AnchorEveryMeasure_AnchorsEachBarLine_KeepsOtherAnchors_AndMovesNothing()
    {
        var h = Harness();
        var grid = Grid(h);

        _last = h.Maintenance.AnchorEveryMeasure();

        Assert.Equal([0, 4, 6, 8, 12, 16, 20, 24, 28], Anchors(h));
        Assert.Equal(grid, Grid(h));
        Assert.Equal("Anchored 7 measure starts.", StatusText());
        Assert.Single(h.History.GetUndoSteps());
    }

    [Fact]
    public void AnchorEveryMeasure_IsOneUndoStep()
    {
        var h = Harness();

        _last = h.Maintenance.AnchorEveryMeasure();
        h.History.Undo();

        Assert.Equal([6, 8], Anchors(h));
        h.History.Redo();
        Assert.Equal(9, Anchors(h).Count);
    }

    [Fact]
    public void AnchorEveryMeasure_WhenEveryBarLineIsAnchored_RecordsNothing()
    {
        var h = Harness();
        _last = h.Maintenance.AnchorEveryMeasure();

        _last = h.Maintenance.AnchorEveryMeasure();

        Assert.Single(h.History.GetUndoSteps());
        Assert.Equal("Every measure already starts on an anchor.", StatusText());
    }

    [Fact]
    public void RemoveAllAnchors_ClearsEveryAnchor_FermataToo_AndMovesNothing()
    {
        var h = Harness();
        var beats = h.State.ActiveProject!.Beats;
        Assert.Equal(FermataEditResult.Applied, FermataEdit.Apply(beats, 17, 250, keepLaterBeatsInPlace: false));
        var grid = Grid(h);

        _last = h.Maintenance.RemoveAllAnchors();

        Assert.Empty(Anchors(h));
        Assert.True(beats[17].HasFermata);
        Assert.Equal(grid, Grid(h));
        Assert.Equal("Removed 4 beat anchors.", StatusText());

        h.History.Undo();
        Assert.Equal([6, 8, 17, 18], Anchors(h));
        Assert.Equal(grid, Grid(h));
    }

    [Fact]
    public void RemoveAllAnchors_WithNoAnchor_RecordsNothing()
    {
        var h = new ChartPowerToolsTests.Harness();

        _last = h.Maintenance.RemoveAllAnchors();

        Assert.Empty(h.History.GetUndoSteps());
        Assert.Equal("No beat is an anchor.", StatusText());
    }

    [Fact]
    public void BothVerbs_OnALockedBeatMap_ChangeNothing()
    {
        var h = Harness();
        h.State.ActiveProject!.IsBeatMapLocked = true;

        _last = h.Maintenance.AnchorEveryMeasure();
        _last = h.Maintenance.RemoveAllAnchors();

        Assert.Equal([6, 8], Anchors(h));
        Assert.Empty(h.History.GetUndoSteps());
    }

    /// <summary>The point of the verb (#1492, #1512): a drag inside a bar re-spaces only that bar's beats.</summary>
    [Fact]
    public void AfterAnchorEveryMeasure_DraggingAMidMeasureBeat_MovesOnlyBeatsInItsMeasure()
    {
        var h = new ChartPowerToolsTests.Harness();
        var beats = h.State.ActiveProject!.Beats;
        _last = h.Maintenance.AnchorEveryMeasure();
        var original = TempoMapRecalculator.Snapshot([.. beats]);

        TempoMapRecalculator.Recalculate(beats, original, 10, beats[10].Time + 120);

        var moved = Enumerable.Range(0, beats.Count).Where(i => Math.Abs(beats[i].Time - original[i].Time) > 1e-6).ToList();
        Assert.NotEmpty(moved);
        Assert.All(moved, i => Assert.InRange(i, 9, 11));
        Assert.Equal(original[8].Time, beats[8].Time);
        Assert.Equal(original[12].Time, beats[12].Time);
    }

    /// <summary>Without the anchors the same drag moves the next measure too, so the test above is not vacuous.</summary>
    [Fact]
    public void WithoutAnchors_TheSameDrag_MovesLaterMeasures()
    {
        var h = new ChartPowerToolsTests.Harness();
        var beats = h.State.ActiveProject!.Beats;
        var original = TempoMapRecalculator.Snapshot([.. beats]);

        TempoMapRecalculator.Recalculate(beats, original, 10, beats[10].Time + 120);

        Assert.NotEqual(original[12].Time, beats[12].Time);
    }

    [Theory]
    [InlineData(null, null, 0, 32)]
    [InlineData(2, 3, 4, 12)]
    [InlineData(8, null, 28, 32)]
    [InlineData(null, 1, 0, 4)]
    public void Span_IsTheBeatsOfTheMeasures(int? from, int? to, int first, int end)
    {
        var h = new ChartPowerToolsTests.Harness();

        Assert.Equal((first, end), BeatAnchorEdit.Span(h.State.ActiveProject!.Beats, from, to));
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(3, 2)]
    [InlineData(1, 9)]
    public void Span_OffTheGrid_IsNull(int from, int to) =>
        Assert.Null(BeatAnchorEdit.Span(new ChartPowerToolsTests.Harness().State.ActiveProject!.Beats, from, to));
}
