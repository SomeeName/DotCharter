using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tests.Audio.Dsp.RsToneConversion;

/// <summary>
///     Pins what the converter makes, bit for bit, for every catalogue gear (#1758):
///     each gear at its knobs' minimum, default, maximum and an off-grid value, with
///     no game tables and with the synthetic ones, plus one whole tone per amp (the
///     trailing gain and the filled defaults). Every module, param value (as raw float
///     bits) and report note goes into one digest. A refactor of the converter must keep
///     the digest; a real behaviour change updates it on purpose.
/// </summary>
public sealed class RsToneConverterGoldenTests
{
    private const string ExpectedDigest = "00C6CCD02E2DB874A50F623C5EAB9C9E03CF0522DEABF243B57DF4A15AE41DCD";

    [Fact]
    public void EveryGear_ConvertsToThePinnedModules()
    {
        var text = Transcript(out var lines);

        // A digest over nothing would pin nothing: every catalogue gear must be in it.
        Assert.True(lines > 4 * RsGearCatalog.Shared.AllGear.Count(), $"only {lines} lines");
        var digest = Digest(text);
        Assert.True(digest == ExpectedDigest, $"the converter's output changed: digest {digest}, pinned {ExpectedDigest}");
    }

    internal static string Transcript(out int lines)
    {
        // Report notes format numbers: the same digest on every machine's culture.
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        try
        {
            using (SyntheticRsGame.UseNone())
                AppendAll(sb, "none");
            using (SyntheticRsGame.Use())
                AppendAll(sb, "synthetic");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }

        lines = sb.ToString().Count(c => c == '\n');
        return sb.ToString();
    }

    private static string Digest(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static void AppendAll(StringBuilder sb, string tables)
    {
        var catalog = RsGearCatalog.Shared;
        var gears = catalog.AllGear.OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
        foreach (var gear in gears)
        {
            foreach (var (label, pick) in Probes)
            {
                var knobs = new Dictionary<string, float>(StringComparer.Ordinal);
                foreach (var knob in gear.Knobs ?? [])
                    knobs[knob.Key] = pick(knob);
                var report = new ConversionReport();
                var modules = RsToneConverter.ConvertGear(Gear(gear, knobs), catalog, RsGearOverrides.Shared, report);
                sb.Append(tables).Append(' ').Append(gear.Key).Append(' ').Append(label).Append('\n');
                Append(sb, modules, report);
            }
        }

        var cab = gears.First(g => g.Type == "Cabinets").Key;
        var converter = new RsToneConverter();
        foreach (var amp in gears.Where(g => g.Type == "Amps"))
        {
            var knobs = (amp.Knobs ?? []).ToDictionary(k => k.Key, k => k.DefaultValue, StringComparer.Ordinal);
            var tone = new RsTone("golden", "golden", -2.5f, [], new RsAmp(amp.Key, amp.Category, knobs),
                new RsCab(cab, null, new Dictionary<string, float>()), [], [], []);
            var preset = converter.Convert(tone, out var report);
            sb.Append(tables).Append(" tone ").Append(amp.Key).Append('\n');
            Append(sb, preset.Modules, report);
            Append(sb, converter.ConvertFilled(tone, out var filledReport).Modules, filledReport);
        }
    }

    private static readonly (string Label, Func<RsGearKnob, float> Pick)[] Probes =
    [
        ("min", k => k.MinValue),
        ("default", k => k.DefaultValue),
        ("max", k => k.MaxValue),
        ("offgrid", k => k.MinValue + 0.37f * (k.MaxValue - k.MinValue))
    ];

    private static RsGear Gear(RsGearData gear, IReadOnlyDictionary<string, float> knobs) => gear.Type switch
    {
        "Amps" => new RsAmp(gear.Key, gear.Category, knobs),
        "Cabinets" => new RsCab(gear.Key, gear.Category, knobs),
        "Racks" => new RsPedal(RsGearRole.Rack, 1, gear.Key, RsGearType.Rack, gear.Category, knobs),
        _ => new RsPedal(RsGearRole.PrePedal, 1, gear.Key, RsGearType.Pedal, gear.Category, knobs)
    };

    private static void Append(StringBuilder sb, IReadOnlyList<DcRigModule> modules, ConversionReport report)
    {
        foreach (var module in modules)
        {
            sb.Append("  ").Append(module.ModuleTypeId);
            foreach (var (id, value) in module.Params.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                sb.Append(' ').Append(id).Append('=')
                    .Append(BitConverter.SingleToInt32Bits(value).ToString("X8", CultureInfo.InvariantCulture));
            }

            sb.Append('\n');
        }

        foreach (var note in report.Notes)
            sb.Append("  # ").Append(note.Kind).Append(' ').Append(note.GearKey).Append(' ').Append(note.Message).Append('\n');
    }
}
