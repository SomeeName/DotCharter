using System.Text.Json;
using DotCharter.Services.Export;
using DotCharter.Services.Export.Package;
using DotCharter.Services.Export.Rocksmith;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tests.Services.Export;

/// <summary>
///     #1276: the Extended Range mod switches up to 26 tones, Tone_A to Tone_Z. A package names every planned slot next
///     to Tone_Base in the arrangement's manifest and in the .hsan header, ships one definition per named tone (its Key
///     matching the name, case-insensitive), and its SNG tone changes use id 0 for A up to 25 for Z. A chart with five
///     tones or fewer is unchanged (pinned by the "four_slots" scenario in <see cref="RocksmithPackageBytePinTests" />).
/// </summary>
public sealed class ToneSlotsAtoZExportTests
{
    private static readonly string[] Changes = ["t_one", "t_two", "t_three", "t_four", "t_five"];

    [Fact]
    public void Six_tones_write_Tone_A_to_Tone_E_with_matching_definitions_header_names_and_sng_ids()
    {
        var (project, options) = SixToneProject();
        var warnings = new List<string>();

        var arrangement = new RocksmithPackageBuilder(new FakeAppLogger())
            .ConvertArrangements(project, options, 32_000, warnings).Single(a => a.ChartName == "Lead");
        var meta = RsPackageMetadataFactory.Create(project, options);

        Assert.Equal("t_base", arrangement.ToneBase);
        Assert.Equal(Changes, arrangement.ToneSlots);
        Assert.DoesNotContain(warnings, w => w.Contains("declares tone", StringComparison.Ordinal));

        using var manifest = JsonDocument.Parse(RsManifestGenerator.CreateArrangementManifest(meta, arrangement));
        var attributes = Attributes(manifest);
        AssertSlots(attributes);

        // Every named tone has exactly one definition, its Key the name in any case ("T_Five" is defined, "t_five" named).
        var keys = attributes.GetProperty("Tones").EnumerateArray().Select(t => t.GetProperty("Key").GetString()!).ToList();
        foreach (var name in Changes.Prepend("t_base"))
            Assert.Single(keys, k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
        Assert.Contains("T_Five", keys);

        using var header = JsonDocument.Parse(RsManifestGenerator.CreateHeader(meta, [arrangement]));
        AssertSlots(Attributes(header));

        // SNG tone changes: id i is slot letter i, so t_five (Tone_E) is 4.
        Assert.Equal([0, 1, 2, 3, 4], arrangement.Sng.Tones.Select(t => t.ToneId));
    }

    [Fact]
    public void All_slots_cover_A_to_Z_and_the_first_four_are_the_classic_answer()
    {
        var (project, _) = SixToneProject();
        var lead = project.Arrangements[0];

        var all = RsToneSlots.ResolveAll(lead);
        var classic = RsToneSlots.Resolve(lead);

        Assert.Equal(classic.ToneBase, all.ToneBase);
        Assert.Equal(classic.Slots, all.Slots.Take(4));
        Assert.Equal("t_five", all.Slots[4]);
    }

    private static void AssertSlots(JsonElement attributes)
    {
        Assert.Equal("t_base", attributes.GetProperty("Tone_Base").GetString());
        for (var i = 0; i < Changes.Length; i++)
            Assert.Equal(Changes[i], attributes.GetProperty($"Tone_{(char)('A' + i)}").GetString());

        // Unused slots past D are left out.
        Assert.False(attributes.TryGetProperty("Tone_F", out _));
        Assert.False(attributes.TryGetProperty("Tone_Z", out _));
    }

    private static JsonElement Attributes(JsonDocument document) =>
        document.RootElement.GetProperty("Entries").EnumerateObject().First().Value.GetProperty("Attributes");

    private static (ChartProject Project, RocksmithBuildOptions Options) SixToneProject()
    {
        var project = RocksmithPackageBuilderTests.CreateProject();
        var lead = project.Arrangements[0];
        lead.ToneBase = "t_base";
        lead.ToneA = lead.ToneB = lead.ToneC = lead.ToneD = "";
        lead.StartingTone = "";
        lead.ToneChanges.Clear();
        for (var i = 0; i < Changes.Length; i++)
        {
            lead.ToneChanges.Add(new ToneChange
            {
                Position = TimelineMath.PositionFromMs(4_000 + (i * 4_000), project.Beats),
                ToneName = Changes[i]
            });
        }

        foreach (var key in new[] { "t_base", "t_one", "t_two", "t_three", "t_four", "T_Five" })
        {
            var json = RsToneJsonWriter.Write(RsToneAuthoring.CreateDefaultTone(key, key, RsGearCatalog.Shared));
            project.ToneDefinitions.Add(new ToneDefinition { Key = key, Name = key, Json = json });
        }

        return (project, new RocksmithBuildOptions { OutputPath = "unused_p.psarc", AudioPath = "unused.wem", SongLengthMs = 32_000, IncludeVocals = false });
    }
}
