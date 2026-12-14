using DotCharter.Rendering.Data;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Tone.Infrastructure.Storage;
using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     #1197: a string the Shape page's Ghost column shows as a ghost is drawn as a ghost gem on the 2D
///     timeline, whether the bar's mask is inferred from its opening, ticked and saved on the shape, or set on
///     its template, and a saved mask survives save and reload.
/// </summary>
public sealed class GripGhostTimelineTests : IDisposable
{
    private static readonly int TwoGhosts = ChordTemplate.GhostBit(2) | ChordTemplate.GhostBit(3);

    private readonly string _dir = Directory.CreateTempSubdirectory("dotcharter_grip_ghost_").FullName;

    public void Dispose() => BestEffortDelete.Directory(_dir);

    /// <summary>The owner's G5 at M59: grip 6 / 8 / 9 on strings 5, 3 and 2, with only the 6 played.</summary>
    private static GripInspectorRig OwnerShape(out HandShape shape, bool strumAll = false)
    {
        var rig = new GripInspectorRig();
        var grip = rig.Grip(new() { [5] = 6, [3] = 8, [2] = 9 });
        grip.Fingers[5] = 1;
        grip.Fingers[3] = 3;
        grip.Fingers[2] = 4;
        shape = rig.Shape(grip, 0, 4);
        if (strumAll) rig.Strum(new(0), grip);
        else rig.Level.Notes.Add(new GuitarNote { Position = new(0), StringIndex = 5, Fret = 6 });
        return rig;
    }

    [Fact]
    public void TheGhostsTheInspectorShowsForAnUnplayedGripFret_AreDrawnOnTheTimeline()
    {
        var rig = OwnerShape(out var shape);
        rig.Select(SoundSelectionKind.HandShape, [shape], []);
        Assert.True(rig.Row(3).IsGhost);
        Assert.True(rig.Row(2).IsGhost);
        Assert.False(rig.Row(5).IsGhost);

        var bar = Snapshot(rig.Arrangement).HandShapes[0];

        Assert.Equal(TwoGhosts, bar.GhostMask);
        Assert.Equal(8, bar.GhostFret(3));
        Assert.Equal(9, bar.GhostFret(2));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void TickingGhostOnTwoStrings_ThroughTheInspectorsSave_DrawsBothGhostGems(int scope)
    {
        var rig = OwnerShape(out var shape, strumAll: true);
        rig.Select(SoundSelectionKind.HandShape, [shape], []);
        rig.Vm.ScopeIndex = scope;
        Assert.Equal(0, Snapshot(rig.Arrangement).HandShapes[0].GhostMask);

        rig.Row(3).IsGhost = true;
        rig.Row(2).IsGhost = true;
        rig.Vm.SaveFingeringCommand.Execute(null);

        var bar = Snapshot(rig.Arrangement).HandShapes[0];
        Assert.Equal(TwoGhosts, bar.GhostMask);
        Assert.Equal(8, bar.GhostFret(3));
        Assert.Equal(9, bar.GhostFret(2));
    }

    [Fact]
    public void AnAuthoredEmptyMask_DrawsNoInferredGhosts()
    {
        var rig = OwnerShape(out var shape);
        shape.GhostMask = 0;

        Assert.Equal(0, Snapshot(rig.Arrangement).HandShapes[0].GhostMask);
    }

    [Fact]
    public void ShapeAndTemplateMasks_BothDraw_AndSurviveSaveAndReload()
    {
        var rig = OwnerShape(out var shapeLevel, strumAll: true);
        shapeLevel.GhostMask = TwoGhosts;
        var templated = rig.Grip(new() { [1] = 5, [2] = 7, [3] = 7 });
        templated.GhostMask = ChordTemplate.GhostBit(1);
        rig.Shape(templated, 8, 12);
        rig.Strum(new(8), templated);

        AssertBothBars(Snapshot(rig.Arrangement));

        var path = Path.Combine(_dir, "ghosts.rscp");
        new RscpChartSerializer().Save(path, rig.Project);
        var loaded = new RscpChartSerializer().Load(path);

        AssertBothBars(Snapshot(loaded.Arrangements[0]));
    }

    private static void AssertBothBars(FrameSnapshot snapshot)
    {
        Assert.Equal(2, snapshot.HandShapeCount);
        Assert.Equal(TwoGhosts, snapshot.HandShapes[0].GhostMask);
        Assert.Equal(9, snapshot.HandShapes[0].GhostFret(2));
        Assert.Equal(ChordTemplate.GhostBit(1), snapshot.HandShapes[1].GhostMask);
        Assert.Equal(5, snapshot.HandShapes[1].GhostFret(1));
    }

    private static FrameSnapshot Snapshot(Arrangement arrangement)
    {
        var level = arrangement.Levels[0];
        var ctx = new SnapshotUpdateContext
        {
            ActiveBeats = [.. Enumerable.Range(0, 16).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120 })],
            ActiveNotes = level.Notes,
            ActiveChords = level.Chords,
            ActiveAnchors = level.Anchors,
            ActiveHandShapes = level.HandShapes,
            ActiveTemplates = arrangement.ChordTemplates,
            HandShapeFindings = new HashSet<HandShape>()
        };
        var snapshot = new FrameSnapshot();
        FrameSnapshot.BuildSnapshot(0, 8000, 0, snapshot, ctx, []);
        return snapshot;
    }
}
