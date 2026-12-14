// Spillover (ABI v37): the rig-wide "let delay and reverb tails ring through a tone
// switch" setting. It is persisted in RigConfig and written to EVERY seat's chain,
// each of which replays it onto every engine it is attached to — so a device change
// never quietly turns it off. Pure: no view, testable over a fake config and chains.

using DotCharter.Tone.Audio.Dsp;

namespace DotCharter.Tone.UI.Logic;

internal sealed class RigSpilloverSetting
{
    private readonly IRigConfigService _config;
    private readonly IPlayerDspChains _chains;
    private bool? _value;

    public RigSpilloverSetting(IRigConfigService config, IPlayerDspChains chains)
    {
        _config = config;
        _chains = chains;
    }

    /// <summary>The setting (<c>RigConfig.RigSpillover</c>, on by default; on when
    /// the config cannot be read). Read once, then remembered.</summary>
    public bool Value => _value ??= Read();

    /// <summary>Persists <paramref name="value" /> and writes it to every seat's
    /// chain. False (and nothing written) when it is already the setting.</summary>
    public bool Set(bool value)
    {
        if (Value == value) return false;
        _value = value;
        _config.UpdateRigConfig(c => c.RigSpillover = value);
        foreach (var chain in _chains.All) chain.Spillover = value;
        return true;
    }

    private bool Read()
    {
        try { return _config.LoadRigConfig().RigSpillover; }
        catch (Exception) { return true; }
    }
}
