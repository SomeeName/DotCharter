using System.Xml.Linq;
using DotCharter.Services.Export.DlcBuilder;
using DotCharter.Services.Parsing.Xml.Song;
using DotCharter.Tests.Ai.Generate;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tests.Services.Export;

/// <summary>
///     A tone's key is written in three places: the arrangement's tone slots and tone changes in the
///     RS XML, the slots in the <c>.rs2dlc</c>, and the tone body's <c>Key</c> there. When they disagree
///     nothing throws: DLC Builder lists the tones and marks them "(Unused)".
/// </summary>
public sealed class ToneKeyConsistencyTests
{
    private static readonly Rs2DlcProjectBuilder.Rs2DlcBuildOptions Options =
        new("song.wav", "cover.png", 32_000, "Tester");

    private static (ChartProject Project, Arrangement Arrangement) ProjectWith(
        params string[] keys)
    {
        var beats = GenerateFakes.Beats(bars: 16);
        var project = new ChartProject { Chart = { SongName = "My Song", Artist = "Tester" } };
        foreach (var beat in beats) project.Beats.Add(beat);

        var arrangement = new Arrangement { Name = "Lead" };
        arrangement.Levels.Add(new ChartLevel { DifficultyIndex = 0 });
        for (var i = 0; i < 6; i++) arrangement.TuningPitches.Add(new TuningOffset(0));

        for (var i = 0; i < keys.Length; i++) arrangement.ToneChanges.Add(GenerateFakes.At(4_000 + (i * 6_000), beats, keys[i]));

        arrangement.ToneBase = keys[0];
        arrangement.ToneA = keys.Length > 1 ? keys[1] : "";
        arrangement.ToneB = keys.Length > 2 ? keys[2] : "";
        foreach (var key in keys)
        {
            arrangement.ToneNames.Add(key);

            // A DISPLAY name that is not the key, because the chain keys on the KEY.
            var tone = RsToneAuthoring.CreateDefaultTone(key, key + " (a pretty name)", RsGearCatalog.Shared);
            project.ToneDefinitions.Add(new ToneDefinition { Key = key, Name = tone.Name, Json = RsToneJsonWriter.Write(tone) });
        }

        project.Arrangements.Add(arrangement);
        return (project, arrangement);
    }

    private static XElement WriteXml(ChartProject project, Arrangement arrangement)
    {
        var single = new ChartProject { Chart = project.Chart };
        foreach (var beat in project.Beats) single.Beats.Add(beat);
        single.Arrangements.Add(arrangement);
        return new RsXmlSongWriter().Write(single, 32_000).Root!;
    }

    [Fact]
    public void The_XML_names_one_tone_change_per_placed_change_and_declares_every_one()
    {
        var (project, arrangement) = ProjectWith("Verse", "Chorus", "Solo");
        var song = WriteXml(project, arrangement);

        var events = song.Element("tones")!.Elements("tone")
            .Select(e => e.Attribute("name")!.Value).ToList();
        Assert.Equal(["Verse", "Chorus", "Solo"], events);

        // A change event naming a tone no header slot declares is the fault this
        // arrangement's own writer comment warns about.
        var declared = new[] { "tonebase", "tonea", "toneb", "tonec", "toned" }
            .Select(n => song.Element(n)?.Value)
            .Where(v => !string.IsNullOrEmpty(v))
            .ToList();

        Assert.Equal("Verse", song.Element("tonebase")!.Value);
        foreach (var name in events)
            Assert.Contains(name, declared);
    }

    [Fact]
    public void Every_name_the_XML_uses_resolves_to_a_body_in_the_rs2dlc()
    {
        var (project, arrangement) = ProjectWith("Verse", "Chorus", "Solo");
        var song = WriteXml(project, arrangement);

        var dlc = Rs2DlcProjectBuilder.Build(project, Options);
        var bodies = dlc.Tones
            .Select(t => RsToneJsonParser.TryParse(
                System.Text.Json.JsonSerializer.Serialize(t), out var parsed) ? parsed!.Key : "")
            .ToList();

        Assert.Equal(["Verse", "Chorus", "Solo"], bodies);

        var used = song.Element("tones")!.Elements("tone")
            .Select(e => e.Attribute("name")!.Value)
            .Append(song.Element("tonebase")!.Value)
            .Distinct(StringComparer.Ordinal);

        foreach (var name in used)
            Assert.Contains(name, bodies);
    }

    /// <summary>The arrangement's `.rs2dlc` slots are the same names the XML header
    /// declares — the two halves DLC Builder reads to decide a tone is USED.</summary>
    [Fact]
    public void The_rs2dlc_slots_agree_with_the_XML_header()
    {
        var (project, arrangement) = ProjectWith("Verse", "Chorus", "Solo");
        var song = WriteXml(project, arrangement);
        var dlc = Rs2DlcProjectBuilder.Build(project, Options);
        var fields = (Rs2DlcInstrumentalDto)dlc.Arrangements[0].Fields[0];

        Assert.Equal(song.Element("tonebase")!.Value, fields.BaseTone);
        Assert.Equal(
            new[] { "tonea", "toneb", "tonec", "toned" }
                .Select(n => song.Element(n)?.Value)
                .Where(v => !string.IsNullOrEmpty(v)),
            fields.Tones);
    }

    /// <summary>A display NAME that differs from the key must never leak into the
    /// chain — Rocksmith switches on the key, and a `&lt;tone name&gt;` carrying the
    /// pretty name resolves to nothing.</summary>
    [Fact]
    public void The_display_name_never_stands_in_for_the_key()
    {
        var (project, arrangement) = ProjectWith("Verse", "Chorus");
        var song = WriteXml(project, arrangement);

        var text = song.ToString();
        Assert.DoesNotContain("a pretty name", text, StringComparison.Ordinal);

        // …and the body still CARRIES it, so the charter sees it in DLC Builder.
        Assert.Contains(project.ToneDefinitions,
            d => d.Name.Contains("a pretty name", StringComparison.Ordinal));
    }
}
