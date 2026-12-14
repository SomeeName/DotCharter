using DotCharter.Tone.Audio.Dsp;
using DotCharter.Tone.UI.Controls.Fire;
using DotCharter.Tone.UI.ViewModels.PlayMode;

namespace DotCharter.Tests.UI;

/// <summary>
///     <see cref="RigGearCatalog" /> on its own, over a rig's gear rail and no rig screen
///     (#1762): the chips, the grouped and filtered palette, the in-place badges and the
///     tile pairs. The screen's use of it is <c>RigGearLibraryTests</c>.
/// </summary>
public sealed class RigGearCatalogTests
{
    private static IReadOnlyList<DspModuleType> Catalog() =>
    [
        new DspModuleType("overdrive", "Overdrive", [new DspParamInfo("drive", "Drive", 0f, 1f, 0.5f)]),
        new DspModuleType("delay", "Delay", [new DspParamInfo("mix", "Mix", 0f, 1f, 0.3f)]),
        new DspModuleType("reverb", "Reverb", [new DspParamInfo("mix", "Mix", 0f, 1f, 0.3f)]),
        new DspModuleType("amp", "Amp", [new DspParamInfo("gain", "Gain", 0f, 1f, 0.5f)]),
    ];

    private static (PedalboardViewModel Rig, RigGearCatalog Gear) NewCatalog()
    {
        var rig = TestRigBuilders.Pedalboard(
            new FakeDspChainService(Catalog()), new FakeDspTonePresetService(), FakeLocalization.English());
        return (rig, new RigGearCatalog(rig.GearRail, FakeLocalization.English(), rig.GearRail.AddGearCommand));
    }

    [Fact]
    public void TheChips_AreAllPlusEveryIdentity_WithOnlyAllLit()
    {
        var (_, gear) = NewCatalog();

        Assert.Equal(FireRigCategory.DisplayOrder.Count + 1, gear.CategoryFilters.Count);
        Assert.Null(gear.CategoryFilters[0].Category);
        Assert.Equal(FireRigCategory.DisplayOrder, gear.CategoryFilters.Skip(1).Select(f => f.Category!.Value));
        Assert.Equal([true], gear.CategoryFilters.Where(f => f.IsActive).Select(f => f.Category is null));

        var last = gear.CategoryFilters[^1];
        gear.Activate(last);
        Assert.Same(last, Assert.Single(gear.CategoryFilters, f => f.IsActive));
    }

    [Fact]
    public void Rebuild_GroupsEveryCardOnce_InDisplayOrder_AndBadgesWhatIsInTheRig()
    {
        var (rig, gear) = NewCatalog();
        rig.AddGear(rig.AvailableModules.First(m => m.Id == "delay"));

        var rows = gear.Rebuild(null, rig.Nodes);

        Assert.Equal(rig.GearRail.Cards.Select(c => c.ModuleTypeId).Order(),
            rows.Select(r => r.ModuleTypeId).Order());
        Assert.Equal(rows, gear.Groups.SelectMany(g => g.Items));
        var order = FireRigCategory.DisplayOrder.ToList();
        Assert.Equal(gear.Groups.Select(g => order.IndexOf(g.Category)).Order(),
            gear.Groups.Select(g => order.IndexOf(g.Category)));
        Assert.All(rows, r => Assert.Equal(FireRigCategory.ForModule(r.ModuleTypeId), r.Category));
        Assert.Equal(["delay"], rows.Where(r => r.IsInRig).Select(r => r.ModuleTypeId));
    }

    [Fact]
    public void Rebuild_WithAnIdentity_KeepsOnlyThatIdentity()
    {
        var (rig, gear) = NewCatalog();
        var wanted = FireRigCategory.ForModule("amp");

        var rows = gear.Rebuild(wanted, rig.Nodes);

        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.Equal(wanted, r.Category));
        Assert.Equal(wanted, Assert.Single(gear.Groups).Category);
    }

    [Fact]
    public void RefreshBadges_FollowsTheChain_OnTheSameRows()
    {
        var (rig, gear) = NewCatalog();
        var rows = gear.Rebuild(null, rig.Nodes);
        Assert.DoesNotContain(rows, r => r.IsInRig);

        rig.AddGear(rig.AvailableModules.First(m => m.Id == "reverb"));
        gear.RefreshBadges(rig.Nodes);

        Assert.Equal(["reverb"], rows.Where(r => r.IsInRig).Select(r => r.ModuleTypeId));
    }

    [Fact]
    public void Find_ReturnsTheCurrentRowForAUnit_AndNullForNone()
    {
        var (rig, gear) = NewCatalog();
        var first = gear.Rebuild(null, rig.Nodes).First(r => r.ModuleTypeId == "delay");
        var second = gear.Rebuild(null, rig.Nodes).First(r => r.ModuleTypeId == "delay");

        Assert.NotSame(first, second);
        Assert.Same(second, gear.Find("delay"));
        Assert.Null(gear.Find(null));
        Assert.Null(gear.Find("no-such-unit"));
    }

    [Fact]
    public void PairTiles_PairsInOrder_AndLeavesAnOddLastRowAlone()
    {
        var (rig, gear) = NewCatalog();
        var rows = gear.Rebuild(null, rig.Nodes).Take(3).ToList();

        var pairs = RigGearCatalog.PairTiles(rows);

        Assert.Equal(2, pairs.Count);
        Assert.Same(rows[0], pairs[0].Left);
        Assert.Same(rows[1], pairs[0].Right);
        Assert.Same(rows[2], pairs[1].Left);
        Assert.False(pairs[1].HasRight);
    }
}
