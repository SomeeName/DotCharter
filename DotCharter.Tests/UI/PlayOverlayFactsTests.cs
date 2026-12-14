using DotCharter.Presentation.Screens.PlayMode;

namespace DotCharter.Tests.UI;

/// <summary>
///     The in-run overlays from <c>Play Overlays.dc.html</c>: the count-in's
///     beat pips and the pause header's run figures.
/// </summary>
public sealed class PlayOverlayFactsTests
{
    /// <summary>
    ///     The pips fill as the count runs down. Drawn from the SAME counter the
    ///     figure prints, so a change to the number of count-in steps moves both
    ///     — a hard-coded row of pips is decoration that eventually contradicts
    ///     the digit beside it.
    /// </summary>
    [Theory]
    [InlineData(3, 1)] // first beat: one lit
    [InlineData(2, 2)]
    [InlineData(1, 3)] // last beat: all lit
    [InlineData(0, 3)] // "GO" — the count is over, nothing un-lights
    public void TheBeatPipsFillAsTheCountRunsDown(int countdownValue, int expectedLit)
    {
        var pips = CountInPip.Build(countdownValue);

        Assert.Equal(CountInPip.Steps, pips.Count);
        Assert.Equal(expectedLit, pips.Count(p => p.IsLit));
    }

    /// <summary>The lit ones are a PREFIX — a gap in the middle would read as a
    /// skipped beat.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(2)]
    [InlineData(1)]
    public void TheLitPipsAreAContiguousPrefix(int countdownValue)
    {
        var lit = CountInPip.Build(countdownValue).Select(p => p.IsLit).ToList();
        var firstDark = lit.IndexOf(false);
        if (firstDark < 0) return;
        Assert.All(lit.Skip(firstDark), on => Assert.False(on));
    }

    /// <summary>
    ///     A pause with no judged run behind it prints NOTHING rather than
    ///     0 % / 0 / 0. The owner's rule is no stub data, and a zeroed run
    ///     readout is the most convincing stub there is — it looks like a
    ///     measurement.
    /// </summary>
    [Fact]
    public void AnEmptyPauseSnapshotAdvertisesThatItHasNoRun()
    {
        Assert.False(PausedRunFacts.Empty.HasRun);
        Assert.False(PausedRunFacts.Empty.HasSection);
        Assert.Equal("", PausedRunFacts.Empty.AccuracyLabel);
        Assert.Equal("", PausedRunFacts.Empty.ScoreLabel);
    }

    /// <summary>A run before the first section marker has no section, and says
    /// so — it does not guess "intro".</summary>
    [Fact]
    public void ASnapshotWithNoSection_HidesTheSectionLabel()
    {
        var facts = new PausedRunFacts { HasRun = true, ScoreLabel = "1,200" };
        Assert.True(facts.HasRun);
        Assert.False(facts.HasSection);

        Assert.True(new PausedRunFacts { HasRun = true, SectionLabel = "chorus" }.HasSection);
    }

    /// <summary>The pause snapshot: the section the playhead is inside
    /// (half-open, so a boundary belongs to the NEXT section), nothing before the
    /// first marker, and the clock in m:ss.</summary>
    [Fact]
    public void Capture_PicksTheSectionUnderThePlayheadAndFormatsTheClock()
    {
        (string, double, double)[] sections = [("intro", 1_000, 5_000), ("verse", 5_000, 20_000)];

        var atBoundary = PausedRunFacts.Capture(87.5, 12, 3400, sections, nowMs: 5_000, totalMs: 185_400);
        Assert.True(atBoundary.HasRun);
        Assert.Equal("verse", atBoundary.SectionLabel);
        Assert.Equal("0:05", atBoundary.ElapsedLabel);
        Assert.Equal("3:05", atBoundary.TotalLabel);

        var beforeFirst = PausedRunFacts.Capture(0, 0, 0, sections, nowMs: 500, totalMs: 0);
        Assert.False(beforeFirst.HasSection);
        Assert.Equal("0:00", beforeFirst.TotalLabel);
    }

    /// <summary>
    ///     Esc walks the pedalboard's three stacked layers down in the order
    ///     they were opened: the save modal, then the tone drawer, then the
    ///     board. Get the order wrong and Esc closes the whole board out from
    ///     under an open drawer, losing the browser's search and selection.
    /// </summary>
    [Fact]
    public void EscapeUnstacksTheBoardsLayersInOpeningOrder()
    {
        var body = ViewModelSource();
        var start = body.IndexOf("public bool TryClose()", StringComparison.Ordinal);
        Assert.True(start > 0, "the rig's TryClose moved — this guard is blind");
        var end = body.IndexOf("void OpenPedalboard()", start, StringComparison.Ordinal);
        Assert.True(end > start, "OpenPedalboard no longer follows TryClose — repoint this guard");
        var chain = body[start..end];

        var save = chain.IndexOf("IsSaveDialogOpen", StringComparison.Ordinal);
        var drawer = chain.IndexOf("IsBrowserOpen", StringComparison.Ordinal);
        var board = chain.LastIndexOf("IsPedalboardOpen = false;", StringComparison.Ordinal);

        Assert.True(save > 0 && drawer > 0 && board > 0,
            "one of the three pedalboard layers is no longer handled by Esc");
        Assert.True(save < drawer, "the save modal must close before the tone drawer");
        Assert.True(drawer < board, "the tone drawer must close before the board itself");
    }

    /// <summary>The rig's own Esc walk: Play Mode's <c>RunController.TryCloseOverlay</c>
    /// reaches the rig's layers through <c>PlayModeToneRigViewModel.TryClose</c>.</summary>
    private static string ViewModelSource()
    {
        var path = UiSourceTree.Resolve(Path.Combine(TestPaths.RepoRoot(), "DotCharter.UI", "ViewModels", "PlayMode",
            "PlayModeToneRigViewModel.cs"));
        Assert.True(File.Exists(path), "PlayModeToneRigViewModel.cs moved — this guard is blind");
        return UiSourceTree.ReadAllText(path);
    }
}
