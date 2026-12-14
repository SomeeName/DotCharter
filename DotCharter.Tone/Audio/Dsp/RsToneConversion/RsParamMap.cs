// RsParamMap: the target params one converted module collects, each clamped to its DcRigTargetCatalog range, plus the gear's static pins from RsGearOverrides.
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.DcRigTargetCatalog;

namespace DotCharter.Tone.Audio.Dsp.RsToneConversion;

// ------------------------------------------------------------- RsParamMap

/// <summary>Accumulates params for one module, clamping every set to the
/// target catalogue range and applying static override pins at the end.</summary>
internal sealed class RsParamMap
{
    private readonly string _module;
    private readonly RsGearOverrides? _overrides;
    private readonly string? _gearKey;
    private readonly Dictionary<string, float> _params = new(StringComparer.Ordinal);

    public RsParamMap(string module, RsGearOverrides? overrides = null, string? gearKey = null)
    {
        _module = module;
        _overrides = overrides;
        _gearKey = gearKey;
    }

    public string Module => _module;

    public bool Has(string id) => _params.ContainsKey(id);

    public bool TryGet(string id, out float value) => _params.TryGetValue(id, out value);

    public void Set(string id, float value) => _params[id] = Clamp(_module, id, value);

    /// <summary>Sets only when no pot mapped the param yet — for pinning a
    /// calibrated value where the catalogue default would be wrong for RS
    /// parity (e.g. reverb mix).</summary>
    public void SetIfAbsent(string id, float value)
    {
        if (!_params.ContainsKey(id)) Set(id, value);
    }

    /// <summary>Applies static override pins for this gear (clamped to range).</summary>
    public void ApplyStatic()
    {
        if (_overrides is null || _gearKey is null) return;
        var pins = _overrides.GetStaticParams(_gearKey);
        if (pins is null) return;
        foreach (var pin in pins)
            Set(pin.Key, pin.Value);
    }

    public IReadOnlyDictionary<string, float> Build() => _params;
}
