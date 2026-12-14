using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Presentation.Screens.Editor;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Arrangements;
using DotCharter.Tests.Presentation.Dialogs;
using DotCharter.Tests.Services.Editing.Arrangements;

namespace DotCharter.Tests.Presentation.Editor;

/// <summary>Arrangements ▸ Convert tuning's rows follow the instrument, run the command and open the report when it has lines.</summary>
public sealed class ConvertTuningMenuTests
{
    [Fact]
    public void Rows_follow_the_instrument_of_the_arrangement_being_charted()
    {
        var (menu, state, _) = Menu(Bass(), Guitar());

        Assert.Contains("4 strings: E A D G", menu.Targets.Select(t => t.Label));
        Assert.Contains("5 strings: B E A D G", menu.Targets.Select(t => t.Label));
        Assert.DoesNotContain(menu.Targets, t => t.Label.StartsWith("6 strings", StringComparison.Ordinal));

        state.ActiveArrangement = state.ActiveProject!.Arrangements[1];

        Assert.Contains("6 strings: E A D G B E", menu.Targets.Select(t => t.Label));
        Assert.Contains("6 strings: D A D G B E", menu.Targets.Select(t => t.Label));
    }

    [Fact]
    public void A_row_adds_the_copy_and_opens_the_localized_report()
    {
        var (menu, state, dialogs) = Menu(Bass());

        menu.Targets.Single(t => t.Label == "4 strings: E A D G").Command.Execute(null);

        Assert.Equal(2, state.ActiveProject!.Arrangements.Count);
        Assert.Equal(typeof(ITextDocumentScreen), dialogs.Shown);
        var outcome = menu.Convert(new TuningConversionTarget(4, [0, 0, 0, 0]));
        Assert.Equal(["Measure 1: moved up 12 semitones, notes: 1."], ConvertTuningMenu.ReportLines(outcome.Conversion!, FakeLocalization.English()));
    }

    private static (ConvertTuningMenu Menu, ProjectState State, RecordingDialogs Dialogs) Menu(params Arrangement[] arrangements)
    {
        var project = new ChartProject();
        for (var i = 0; i < 8; i++) project.Beats.Add(new BeatMarker { Time = i * 500, IsMeasure = i % 4 == 0 });
        foreach (var arrangement in arrangements) project.Arrangements.Add(arrangement);
        var state = new ProjectState { ActiveProject = project, ActiveArrangement = arrangements[0] };
        var command = new ArrangementTuningConversionCommand(TuningConversionServiceTests.Converter(), state,
            new HistoryService(new FakeAppLogger()), RecordingProxy.Create<IChartEditorSurface>().Proxy, new FakeAppLogger());
        var dialogs = new RecordingDialogs();
        return (new ConvertTuningMenu(command, state, dialogs, FakeLocalization.English(), new FakeAppLogger()), state, dialogs);
    }

    private static Arrangement Bass()
    {
        var bass = new Arrangement { Name = "Bass", ArrangementType = ArrangementType.Bass, StringCount = 5, Tuning = ["B", "E", "A", "D", "G"] };
        foreach (var step in new[] { -5, -5, -5, -5, -4 }) bass.TuningPitches.Add(new TuningOffset(step));
        var level = new ChartLevel();
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(0), StringIndex = 0, Fret = 0 });
        bass.Levels.Add(level);
        return bass;
    }

    private static Arrangement Guitar()
    {
        var guitar = new Arrangement { Name = "Lead" };
        for (var i = 0; i < 6; i++) guitar.TuningPitches.Add(new TuningOffset(0));
        guitar.Levels.Add(new ChartLevel());
        return guitar;
    }

    private sealed class RecordingDialogs : IDialogs
    {
        public Type? Shown { get; private set; }

        public bool HasOpenDialog => false;

        public event EventHandler<DialogChange>? Changed { add { } remove { } }

        public Task<TResult?> ShowAsync<TContract, TResult>(Action<TContract>? init = null)
            where TContract : class, IDialogScreen<TResult>
        {
            Shown = typeof(TContract);
            return Task.FromResult<TResult?>(default);
        }

        public Task<bool> MessageAsync(string title, string message, bool isConfirmation = false) => Task.FromResult(false);

        public bool CloseTop() => false;
    }
}
