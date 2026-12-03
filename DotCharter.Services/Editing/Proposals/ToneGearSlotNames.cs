using System.Globalization;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The gear slots of a Rocksmith tone by the names its body uses: Amp, Cabinet, PrePedal1-4, Rack1-4, PostPedal1-4.
/// </summary>
public static class ToneGearSlotNames
{
    /// <summary>Every slot name, in signal order.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        .. Rail("PrePedal"), "Amp", "Cabinet", .. Rail("Rack"), .. Rail("PostPedal")
    ];

    /// <summary>The slot's role and its number on the rail (0 for the amp and the cabinet); false for a name that is no slot.</summary>
    public static bool TryParse(string slot, out RsGearRole role, out int index)
    {
        (role, index) = (RsGearRole.Amp, 0);
        if (!All.Contains(slot, StringComparer.Ordinal)) return false;
        if (slot == "Amp") return true;
        if (slot == "Cabinet")
        {
            role = RsGearRole.Cabinet;
            return true;
        }

        index = slot[^1] - '0';
        role = slot[..^1] switch
        {
            "PrePedal" => RsGearRole.PrePedal,
            "Rack" => RsGearRole.Rack,
            _ => RsGearRole.PostPedal
        };
        return true;
    }

    private static IEnumerable<string> Rail(string prefix) =>
        Enumerable.Range(1, 4).Select(i => prefix + i.ToString(CultureInfo.InvariantCulture));
}
