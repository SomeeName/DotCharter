using DotCharter.Tone.Audio.Vst;
using DotCharter.Tone.UI.ViewModels.Editor;
using DotCharter.Tone.UI.ViewModels.PlayMode;

namespace DotCharter.Tests.UI;

/// <summary>The transport's guitar FX chain (#1764): reorder, persist, engine push and seats, without Avalonia.</summary>
public sealed class GuitarVstChainControllerTests
{
    private readonly FakeAudioPlaybackService _audio = new();
    private readonly List<IReadOnlyList<VstChainEntry>> _saved = [];

    private GuitarVstChainController NewChain() =>
        new(_audio, _saved.Add, path => Path.GetFileNameWithoutExtension(path));

    private static VstChainEntry Entry(string name, int player = 0) =>
        new() { Id = Guid.NewGuid(), PluginPath = $@"C:\{name}.vst3", Player = player };

    [Fact]
    public void Move_ReordersRenumbersSavesAndPushes_AndANoOpTouchesNothing()
    {
        var chain = NewChain();
        chain.Add(Entry("A"), persistChain: false, pushToEngine: false);
        chain.Add(Entry("B"), persistChain: false, pushToEngine: false);
        chain.Add(Entry("C", player: 1), persistChain: false, pushToEngine: false);

        Assert.False(chain.Move(1, 1));
        Assert.False(chain.Move(0, 3));
        Assert.Empty(_saved);
        Assert.Empty(_audio.PushedGuitarChains);

        Assert.True(chain.Move(2, 0));
        Assert.Equal(["C", "A", "B"], chain.Slots.Select(s => s.PluginName));
        Assert.Equal([1, 2, 3], chain.Slots.Select(s => s.DisplayIndex));
        Assert.Equal(1, Assert.Single(_saved)[0].Player);
        Assert.Equal(3, Assert.Single(_audio.PushedGuitarChains).Count);
    }

    [Fact]
    public void Restore_PushesNothing_AndMarksASlotTheScanDidNotFind()
    {
        var chain = NewChain();
        var found = Entry("Found");
        var missing = Entry("Missing");

        chain.Restore([found, missing], [found], "not loaded", "why");
        chain.OnSlotLoadChanged(found.Id, loaded: true);

        Assert.Empty(_audio.PushedGuitarChains);
        Assert.Empty(_saved);
        Assert.False(chain.Slots[0].IsUnavailable);
        Assert.False(chain.Slots[0].IsLoading);
        Assert.True(chain.Slots[1].IsUnavailable);

        chain.Move(0, 1);
        Assert.Equal([found.Id], _audio.PushedGuitarChains[^1].Select(e => e.Id));
        Assert.Equal(2, _saved[^1].Count);
    }

    [Fact]
    public void SetSeats_MutatesTheOneList_AndCollapsesToPlayer1()
    {
        var chain = NewChain();
        var seats = chain.Seats;

        chain.SetSeats([new RigSeatOption(1, "P2"), new RigSeatOption(0, "P1"), new RigSeatOption(-1, "x")]);
        Assert.Same(seats, chain.Seats);
        Assert.Equal([0, 1], chain.Seats.Select(s => s.Player));

        chain.SetSeats(null);
        Assert.Equal(0, Assert.Single(chain.Seats).Player);
    }
}
