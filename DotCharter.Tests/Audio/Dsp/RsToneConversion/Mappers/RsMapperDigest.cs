using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tests.Audio.Dsp.RsToneConversion.Mappers;

/// <summary>
///     One gear-family mapper's output over every catalogue gear it is routed (#1758), as a
///     digest: each gear at its knobs' minimum, default, maximum and an off-grid value, with no
///     game tables and with the synthetic ones. Every module, param (raw float bits) and report
///     note goes in, so a change inside that one mapper moves its digest and no other.
/// </summary>
internal static class RsMapperDigest
{
    public delegate IEnumerable<DcRigModule?> Mapper(RsGear gear, RsGearCatalog catalog, RsGearOverrides overrides, ConversionReport report);

    private static readonly (string Label, Func<RsGearKnob, float> Pick)[] Probes =
    [
        ("min", k => k.MinValue),
        ("default", k => k.DefaultValue),
        ("max", k => k.MaxValue),
        ("offgrid", k => k.MinValue + 0.37f * (k.MaxValue - k.MinValue))
    ];

    /// <summary>The digest of <paramref name="mapper" /> over the gear <paramref name="routed" /> picks;
    /// <paramref name="gears" /> is how many gear it saw, so a digest over nothing cannot pass.</summary>
    public static string Of(Func<RsGearData, bool> routed, Mapper mapper, out int gears)
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        try
        {
            using (SyntheticRsGame.UseNone())
                gears = Append(sb, "none", routed, mapper);
            using (SyntheticRsGame.Use())
                Append(sb, "synthetic", routed, mapper);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    /// <summary>The catalogue's own category of a gear (the routing key of <c>BuildEffect</c>).</summary>
    public static bool InCategory(RsGearData gear, params string[] categories)
        => gear.Type is not ("Amps" or "Cabinets") && categories.Contains(RsGearCatalog.Shared.GetCategory(gear.Key) ?? "");

    private static int Append(StringBuilder sb, string tables, Func<RsGearData, bool> routed, Mapper mapper)
    {
        var count = 0;
        foreach (var data in RsGearCatalog.Shared.AllGear.Where(routed).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            count++;
            foreach (var (label, pick) in Probes)
            {
                var knobs = new Dictionary<string, float>(StringComparer.Ordinal);
                foreach (var knob in data.Knobs ?? [])
                    knobs[knob.Key] = pick(knob);
                var report = new ConversionReport();
                sb.Append(tables).Append(' ').Append(data.Key).Append(' ').Append(label).Append('\n');
                foreach (var module in mapper(Gear(data, knobs), RsGearCatalog.Shared, RsGearOverrides.Shared, report))
                    AppendModule(sb, module);
                foreach (var note in report.Notes)
                    sb.Append("  # ").Append(note.Kind).Append(' ').Append(note.GearKey).Append(' ').Append(note.Message).Append('\n');
            }
        }

        return count;
    }

    private static void AppendModule(StringBuilder sb, DcRigModule? module)
    {
        if (module is null)
        {
            sb.Append("  (none)\n");
            return;
        }

        sb.Append("  ").Append(module.ModuleTypeId);
        foreach (var (id, value) in module.Params.OrderBy(p => p.Key, StringComparer.Ordinal))
            sb.Append(' ').Append(id).Append('=').Append(BitConverter.SingleToInt32Bits(value).ToString("X8", CultureInfo.InvariantCulture));
        sb.Append('\n');
    }

    private static RsGear Gear(RsGearData gear, IReadOnlyDictionary<string, float> knobs) => gear.Type switch
    {
        "Amps" => new RsAmp(gear.Key, gear.Category, knobs),
        "Cabinets" => new RsCab(gear.Key, gear.Category, knobs),
        "Racks" => new RsPedal(RsGearRole.Rack, 1, gear.Key, RsGearType.Rack, gear.Category, knobs),
        _ => new RsPedal(RsGearRole.PrePedal, 1, gear.Key, RsGearType.Pedal, gear.Category, knobs)
    };
}
