using DotCharter.Tone.Audio.Dsp;
using DotCharter.Tone.UI.Logic;

namespace DotCharter.Tests.UI;

/// <summary>
///     The rig-wide spillover switch on its own (#1760): read once from the rig
///     config, persisted on change, and written to EVERY seat's chain.
/// </summary>
public sealed class RigSpilloverSettingTests
{
    [Fact]
    public void It_starts_from_the_persisted_setting()
    {
        IRigConfigService config = new FakeConfigurationService();
        config.UpdateRigConfig(c => c.RigSpillover = false);

        var setting = new RigSpilloverSetting(config, new Chains(2));

        Assert.False(setting.Value);
    }

    [Fact]
    public void A_change_is_persisted_and_written_to_every_seat()
    {
        IRigConfigService config = new FakeConfigurationService();
        var chains = new Chains(3);
        var setting = new RigSpilloverSetting(config, chains);
        Assert.True(setting.Value);

        Assert.True(setting.Set(false));

        Assert.False(setting.Value);
        Assert.False(config.LoadRigConfig().RigSpillover);
        Assert.All(chains.All, chain => Assert.False(chain.Spillover));
    }

    [Fact]
    public void Setting_the_current_value_writes_nothing()
    {
        var chains = new Chains(2);
        var setting = new RigSpilloverSetting(new FakeConfigurationService(), chains);
        ((FakeDspChainService)chains.All[1]).Spillover = false; // a seat that must not be touched

        Assert.False(setting.Set(true));

        Assert.False(chains.All[1].Spillover);
    }

    private sealed class Chains : IPlayerDspChains
    {
        private readonly IDspChainService[] _all;

        public Chains(int seats) => _all = Enumerable.Range(0, seats).Select(_ => (IDspChainService)new FakeDspChainService()).ToArray();

        public int MaxPlayers => _all.Length;
        public IReadOnlyList<IDspChainService> All => _all;
        public IDspChainService For(int player) => _all[Math.Clamp(player, 0, _all.Length - 1)];
        public void AttachEngineToAll(nint engine) { }
    }
}
