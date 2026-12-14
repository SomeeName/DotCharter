using System.Collections.ObjectModel;
using System.Collections.Specialized;
using DotCharter.Tone.Audio.Dsp;
using DotCharter.Tone.UI.ViewModels.PlayMode;

namespace DotCharter.Tests.UI;

/// <summary>
///     <see cref="RigBoardFold" /> on its own, with no rig screen over it (#1762): the fold
///     reads the node list it is handed and nothing else, so these build a rig, add units
///     and fold its <c>Nodes</c>. The screen's wiring of the same fold is
///     <c>AmpFxRigBoardLaneTests</c>.
/// </summary>
public sealed class RigBoardFoldTests
{
    private static IReadOnlyList<DspModuleType> Catalog() =>
    [
        new DspModuleType("overdrive", "Overdrive", [new DspParamInfo("drive", "Drive", 0f, 1f, 0.5f)]),
        new DspModuleType("delay", "Delay", [new DspParamInfo("mix", "Mix", 0f, 1f, 0.3f)]),
        new DspModuleType("reverb", "Reverb", [new DspParamInfo("mix", "Mix", 0f, 1f, 0.3f)]),
        new DspModuleType("amp", "Amp", [new DspParamInfo("gain", "Gain", 0f, 1f, 0.5f)]),
        new DspModuleType("splitter", "Splitter", [new DspParamInfo("enabledBranches", "Branches", 2f, 3f, 2f)]),
        new DspModuleType("merger", "Merger", [new DspParamInfo("mode", "Mode", 0f, 1f, 0f)]),
    ];

    private static PedalboardViewModel NewRig() =>
        TestRigBuilders.Pedalboard(
            new FakeDspChainService(Catalog()), new FakeDspTonePresetService(), FakeLocalization.English());

    private static PedalNodeViewModel Add(PedalboardViewModel rig, string id) =>
        rig.AddGear(rig.AvailableModules.First(m => m.Id == id))!;

    /// <summary>od → splitter [delay(A) | reverb(B)] merger → amp.</summary>
    private static (PedalboardViewModel Rig, PedalNodeViewModel Delay, PedalNodeViewModel Reverb) SplitRig()
    {
        var rig = NewRig();
        Add(rig, "overdrive");
        Add(rig, "splitter");
        var delay = Add(rig, "delay");
        var reverb = Add(rig, "reverb");
        Add(rig, "amp");
        var merger = rig.Nodes.First(n => n.IsMerger);
        Assert.True(rig.DropToRow(delay, rig.Nodes.IndexOf(merger), branch: 1));
        Assert.True(rig.DropToRow(reverb, rig.Nodes.IndexOf(merger), branch: 2));
        return (rig, delay, reverb);
    }

    [Fact]
    public void ASerialChain_FoldsIntoOneRun_AndHasNoLanes()
    {
        var rig = NewRig();
        var od = Add(rig, "overdrive");
        Add(rig, "amp");
        var fold = new RigBoardFold(FakeLocalization.English());

        fold.Refresh(rig.Nodes);

        var run = Assert.IsType<RigSerialSegment>(Assert.Single(fold.Segments));
        Assert.Equal(rig.Nodes.ToArray(), run.Items.ToArray());
        Assert.Empty(fold.LaneBranches());
        Assert.Null(fold.LaneOf(od));
        Assert.Null(fold.LaneFor(1));
        Assert.Equal(-1, fold.RegionBodyStart(rig.Nodes));
    }

    [Fact]
    public void ASplitChain_FoldsIntoRunRegionRun_WithLanesByBranch()
    {
        var (rig, delay, reverb) = SplitRig();
        var fold = new RigBoardFold(FakeLocalization.English());

        fold.Refresh(rig.Nodes);

        Assert.Equal(3, fold.Segments.Count);
        Assert.IsType<RigSerialSegment>(fold.Segments[0]);
        var split = Assert.IsType<RigSplitSegment>(fold.Segments[1]);
        Assert.IsType<RigSerialSegment>(fold.Segments[2]);
        Assert.True(split.Splitter.IsSplitter);
        Assert.True(split.Merger!.IsMerger);

        Assert.Equal([1, 2], fold.LaneBranches());
        Assert.Equal(1, fold.LaneOf(delay));
        Assert.Equal(2, fold.LaneOf(reverb));
        Assert.Same(split.Lanes[1], fold.LaneFor(2));
        Assert.Same(reverb, Assert.Single(fold.LaneFor(2)!.Items));

        // The region's body starts right after the splitter, for the region and for each of its lanes.
        var bodyStart = rig.Nodes.IndexOf(split.Splitter) + 1;
        Assert.Equal(bodyStart, fold.RegionBodyStart(rig.Nodes));
        Assert.Equal(bodyStart, fold.BodyStartOf(split.Lanes[0], rig.Nodes));
        Assert.Equal(-1, fold.BodyStartOf(new RigBoardLane(3, FakeLocalization.English()), rig.Nodes));
    }

    [Fact]
    public void ARefold_KeepsTheSurvivingSegments_AndNeverResets()
    {
        var (rig, _, _) = SplitRig();
        var fold = new RigBoardFold(FakeLocalization.English());
        fold.Refresh(rig.Nodes);
        var before = fold.Segments.ToArray();
        var resets = 0;
        fold.Segments.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset) resets++;
        };

        fold.Refresh(rig.Nodes);

        Assert.Equal(0, resets);
        Assert.Equal(before, fold.Segments.ToArray());
    }

    [Fact]
    public void ReconcileItems_ReachesTheTarget_WithMovesInsteadOfAReset()
    {
        string a = "a", b = "b", c = "c", d = "d";
        var items = new ObservableCollection<string>([a, b, c]);
        var actions = new List<NotifyCollectionChangedAction>();
        items.CollectionChanged += (_, e) => actions.Add(e.Action);

        RigBoardFold.ReconcileItems(items, [c, a, d]);

        Assert.Equal([c, a, d], items);
        Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, actions);
        Assert.Contains(NotifyCollectionChangedAction.Move, actions);
        Assert.Single(actions, x => x == NotifyCollectionChangedAction.Remove); // only b left
        Assert.Single(actions, x => x == NotifyCollectionChangedAction.Add);    // only d came in
    }
}
