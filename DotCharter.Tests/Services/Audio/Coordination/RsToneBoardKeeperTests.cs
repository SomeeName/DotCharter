using DotCharter.Services.Audio.Coordination;
using DotCharter.Tone.Audio.Dsp;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;

namespace DotCharter.Tests.Services.Audio.Coordination;

/// <summary>The player's board while a song tone drives: snapshot, generation-checked
/// restore, and the replay of the driving tone onto a rebuilt engine (#1763).</summary>
public sealed class RsToneBoardKeeperTests
{
    private static DcRigPreset Rig(params string[] modules) =>
        new(modules.Select(m => new DcRigModule(m, new Dictionary<string, float>())).ToList());

    private static string[] Order(IDspChainService chain) =>
        chain.GetNodes().Select(n => n.ModuleTypeId).ToArray();

    private static (FakeDspChainService Chain, RsToneBoardKeeper Keeper) PlayerBoardOnLiveEngine()
    {
        var chain = new FakeDspChainService();
        chain.AttachEngine(1);
        var applier = new DcRigApplier(chain);
        applier.Apply(Rig("overdrive"));
        return (chain, new RsToneBoardKeeper(chain, applier));
    }

    [Fact]
    public async Task ReleaseRestoresThePlayersBoardAndClearsTheDisplacement()
    {
        var (chain, keeper) = PlayerBoardOnLiveEngine();

        keeper.TakeOver();
        keeper.Apply(Rig("delay"), "lead", TestContext.Current.CancellationToken);
        Assert.True(keeper.IsBoardDisplaced);
        Assert.Equal("lead", keeper.ActiveToneKey);
        Assert.Equal(1, keeper.SnapshotNodeCount);
        Assert.Equal(["delay"], Order(chain));

        var released = keeper.Release();
        Assert.Equal("", keeper.ActiveToneKey);
        keeper.RestoreAfter(null, null, released, restoreBoard: true);
        await keeper.RestoreCompletion;

        Assert.Equal(["overdrive"], Order(chain));
        Assert.False(keeper.IsBoardDisplaced);
    }

    [Fact]
    public void AnEngineRebuildReplaysTheDrivingToneOnlyWhileHeld()
    {
        var (chain, keeper) = PlayerBoardOnLiveEngine();
        keeper.TakeOver();
        keeper.Apply(Rig("delay"), "lead", TestContext.Current.CancellationToken);

        chain.AttachEngine(2); // a rebuild empties the chain and raises EngineAttached
        Assert.Equal(["delay"], Order(chain));

        keeper.Release();
        chain.AttachEngine(3);
        Assert.Empty(Order(chain));
    }

    [Fact]
    public void AStoppedGlideIsNotTheToneReplayedOnARebuild()
    {
        var (chain, keeper) = PlayerBoardOnLiveEngine();
        keeper.TakeOver();
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();

        keeper.Apply(Rig("delay"), toneKey: null, stopped.Token);
        chain.AttachEngine(2);

        // Nothing was remembered, so the rebuild falls back to the player's board.
        Assert.Equal(["overdrive"], Order(chain));
    }

    [Fact]
    public async Task ATakeOverInsideAPendingRestoreAdoptsItsBoardAndWins()
    {
        var (chain, keeper) = PlayerBoardOnLiveEngine();
        keeper.TakeOver();
        keeper.Apply(Rig("delay"), "lead", TestContext.Current.CancellationToken);
        var released = keeper.Release();

        // The next run begins before the old restore ran: the live chain is still the
        // old tone, so the snapshot must be the board the restore would have put back.
        keeper.TakeOver();
        keeper.Apply(Rig("reverb"), "clean", TestContext.Current.CancellationToken);
        keeper.RestoreAfter(null, null, released, restoreBoard: true);
        await keeper.RestoreCompletion;

        Assert.Equal(["reverb"], Order(chain));
        Assert.True(keeper.IsBoardDisplaced);

        keeper.RestoreAfter(null, null, keeper.Release(), restoreBoard: true);
        await keeper.RestoreCompletion;
        Assert.Equal(["overdrive"], Order(chain));
    }
}
