using DotCharter.Tone.Diagnostics;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Tone.Audio.Dsp;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Tests.Audio.Tonelab;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tests.Presentation.Dialogs;

/// <summary>
///     The Tone designer's "Play bars": a measure range of the open arrangement plays through the live rig, from
///     the DI take when one is loaded and from the chart synth otherwise; it stops when pressed again or at the
///     end of the range, and it is greyed, with its reason, when no arrangement is open.
/// </summary>
public sealed class TonePlayBarsTests
{
    private const double MeasureMs = 2000;
    private readonly ManualTonelabScheduler _scheduler = new();
    private readonly FakeEngine _engine = new();

    [Fact]
    public void WithoutAnArrangement_TheControlIsGreyed_WithItsReason()
    {
        var bars = Bars(new ProjectState { ActiveProject = new ChartProject() });

        Assert.False(bars.CanPlay);
        Assert.Equal(FakeLocalization.English()["Dialog_Tones_PlayBarsNoArrangement"], bars.UnavailableReason);
        Assert.False(bars.PlayCommand.CanExecute(null));
        bars.PlayCommand.Execute(null);
        Assert.Empty(_engine.Calls);
    }

    [Fact]
    public void WithoutAnySoundSource_TheControlIsGreyed_WithItsReason()
    {
        var bars = Bars(Open());

        Assert.False(bars.CanPlay);
        Assert.Equal(FakeLocalization.English()["Dialog_Tones_PlayBarsNoSource"], bars.UnavailableReason);
    }

    [Fact]
    public void TheDefaultRange_IsBarsOneToFour()
    {
        var bars = Bars(Open(measures: 8));

        Assert.Equal(1, bars.FromMeasure);
        Assert.Equal(4, bars.ToMeasure);
    }

    [Fact]
    public void WithoutADi_ThePickedBars_PlayTheChartOnTheSynth_AndStopAtTheirEnd()
    {
        _engine.CanSynth = true;
        var bars = Bars(Open(measures: 8));
        bars.FromMeasure = 3;
        bars.ToMeasure = 4;

        bars.PlayCommand.Execute(null);

        Assert.Equal(["synth from 4000"], _engine.Calls);
        Assert.True(bars.IsPlaying);
        Assert.Equal(TimeSpan.FromMilliseconds(2 * MeasureMs), _scheduler.LastDelay);

        _scheduler.Elapse();

        Assert.Equal(["synth from 4000", "synth stop"], _engine.Calls);
        Assert.False(bars.IsPlaying);
    }

    [Fact]
    public void WithADi_ThePickedBars_PlayTheDiFromWhereTheyStart_AndNotTheSynth()
    {
        _engine.CanSynth = true;
        _engine.Di = true;
        var bars = Bars(Open(measures: 8));
        bars.FromMeasure = 2;
        bars.ToMeasure = 2;

        bars.PlayCommand.Execute(null);

        Assert.Equal(["di from 2000"], _engine.Calls);
        _scheduler.Elapse();
        Assert.Equal(["di from 2000", "di stop"], _engine.Calls);
    }

    [Fact]
    public void PressingItAgain_Stops_AndTheRangeEndIsKept()
    {
        _engine.CanSynth = true;
        var bars = Bars(Open(measures: 4));

        bars.PlayCommand.Execute(null);
        Assert.Equal("Stop", bars.PlayLabel);
        bars.PlayCommand.Execute(null);

        Assert.Equal(["synth from 0", "synth stop"], _engine.Calls);
        Assert.False(bars.IsPlaying);
        Assert.Equal("Play bars", bars.PlayLabel);
        Assert.Equal(0, _scheduler.Pending);
    }

    [Fact]
    public void ARangeBackwards_IsPulledStraight_AndPastTheLastBar_IsClamped()
    {
        var bars = Bars(Open(measures: 4));

        bars.FromMeasure = 3;
        bars.ToMeasure = 1;
        Assert.Equal((1, 1), (bars.FromMeasure, bars.ToMeasure));
        bars.ToMeasure = 99;
        Assert.Equal(4, bars.ToMeasure);
    }

    [Fact]
    public void TheDesigner_PutsTheSelectedToneOnTheRig_BeforeThePlay()
    {
        _engine.CanSynth = true;
        var project = new ChartProject();
        project.Arrangements.Add(new Arrangement { ArrangementType = ArrangementType.Lead, Name = "Lead", ToneBase = "clean" });
        project.ToneDefinitions.Add(new ToneDefinition
        {
            Key = "clean", Name = "Clean",
            Json = RsToneJsonWriter.Write(RsToneAuthoring.CreateDefaultTone("clean", "Clean", RsGearCatalog.Shared))
        });
        AddBeats(project, 8);
        var state = new ProjectState { ActiveProject = project, ActiveArrangement = project.Arrangements[0] };
        var bars = Bars(state);
        var logger = new FakeAppLogger();
        var chain = new FakeDspChainService([new DspModuleType("amp", "amp", [new DspParamInfo("gain", "gain", 0, 1, 0.5f)])]);
        var preview = new TonePreviewSession(chain, new DcRigApplier(chain))
        {
            OffThreadRunner = action =>
            {
                action();
                return Task.CompletedTask;
            }
        };
        var edit = new ChartEditDialogServices(RecordingProxy.Create<IChartEditorSurface>().Proxy, new HistoryService(logger), state,
            new FakeConfigurationService(), FakeLocalization.English(), logger, FixedChordNamingPolicy.Default);
        using var vm = new ToneDesignerViewModel(edit, new FakeFileStorageService(), FakeTonelabSession.Targets(preview), new DialogMemory(),
            DotCharter.Services.Plugins.PackageFeatures.All, DotCharter.Tests.Presentation.Dialogs.NoOfflineRig.Instance, new ToneChartPlayback(playBars: bars));

        var screen = (DotCharter.Presentation.Contracts.Dialogs.IToneDesignerScreen)vm;
        Assert.Same(bars, screen.PlayBars);
        Assert.False(vm.IsPreviewOn);
        screen.PlayBars.PlayCommand.Execute(null);

        Assert.True(vm.IsPreviewOn);
        Assert.Equal(["synth from 0"], _engine.Calls);
    }

    private TonePlayBars Bars(ProjectState state) => new(state, _engine, FakeLocalization.English(), new InlineDispatcher(), _scheduler);

    private static ProjectState Open(int measures = 8)
    {
        var project = new ChartProject();
        project.Arrangements.Add(new Arrangement { ArrangementType = ArrangementType.Lead, Name = "Lead" });
        AddBeats(project, measures);
        return new ProjectState { ActiveProject = project, ActiveArrangement = project.Arrangements[0] };
    }

    private static void AddBeats(ChartProject project, int measures)
    {
        for (var i = 0; i < measures * 4; i++)
            project.Beats.Add(new BeatMarker { Time = i * MeasureMs / 4, IsMeasure = i % 4 == 0, Bpm = 120 });
    }

    private sealed class FakeEngine : ITonePlayBarsEngine
    {
        public List<string> Calls { get; } = [];
        public bool Di { get; set; }
        public bool CanSynth { get; set; }
        public bool HasDi => Di;
        public bool CanPlaySynth => CanSynth;
        public double SynthSpeed => 1;
        public void PlayDi(double fromMs) => Calls.Add($"di from {fromMs:0}");
        public void StopDi() => Calls.Add("di stop");
        public void PlaySynth(double fromMs) => Calls.Add($"synth from {fromMs:0}");
        public void StopSynth() => Calls.Add("synth stop");
    }

    private sealed class InlineDispatcher : IUiDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
        public void PostNormal(Action action) => action();
        public Task InvokeAsync(Action action)
        {
            action();
            return Task.CompletedTask;
        }

        public Task<T> InvokeAsync<T>(Func<T> func) => Task.FromResult(func());
        public Task<T> InvokeAsync<T>(Func<Task<T>> func) => func();
    }
}
