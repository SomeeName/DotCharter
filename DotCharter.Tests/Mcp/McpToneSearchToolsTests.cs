using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Tests.Services.Editing.Proposals;
using DotCharter.Tone.Audio.Dsp.Tones;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Mcp;

/// <summary>#1602 over a real MCP client: search_tones over the recent projects, and propose_tone_import copying one tone as it is.</summary>
public sealed class McpToneSearchToolsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dotcharter-mcp-search-").FullName;

    public void Dispose() => BestEffortDelete.Directory(_dir);

    private string WriteProject(string file, string song, string key, string descriptor)
    {
        var other = new ChartProposalFixture();
        other.Project.Chart.SongName = song;
        var tone = RsToneAuthoring.CreateDefaultTone(key, key, RsGearCatalog.Shared) with { ToneDescriptors = [descriptor] };
        other.Project.ToneDefinitions.Add(new ToneDefinition { Key = key, Name = key, Json = RsToneJsonWriter.Write(tone) });
        other.Arrangement.ToneBase = key;
        var path = Path.Combine(_dir, file);
        new RscpChartSerializer().Save(path, other.Project);
        return path;
    }

    private AppConfig Recent(params string[] paths)
    {
        var config = new AppConfig();
        config.RecentProjects.AddRange(paths.Select(p => new RecentProjectEntry { Path = p, DisplayName = Path.GetFileName(p) }));
        return config;
    }

    [Fact]
    public async Task Search_tones_finds_the_tone_by_character_and_by_name_and_names_a_broken_project()
    {
        var chorus = WriteProject("a.dcproj", "Song One", "CleanChorus", "$[35723]CHORUS");
        var lead = WriteProject("b.dcproj", "Song Two", "SoloLead", "$[35724]LEAD");
        var broken = Path.Combine(_dir, "broken.dcproj");
        File.WriteAllText(broken, "nope");
        var config = Recent(chorus, lead, broken);
        await using var rig = await McpTestRig.StartAsync(new ChartProposalFixture(), config: () => config);

        var byCharacter = await rig.ReadAsync("search_tones", new { character = "chorus" });
        var byName = await rig.ReadAsync("search_tones", new { query = "solo" });

        var hit = Assert.Single(byCharacter.GetProperty("tones").EnumerateArray());
        Assert.Equal("CleanChorus", hit.GetProperty("key").GetString());
        Assert.Equal("Song One", hit.GetProperty("song").GetString());
        Assert.NotEmpty(hit.GetProperty("chain").GetString()!);
        Assert.Equal("broken.dcproj", Assert.Single(byCharacter.GetProperty("skipped").EnumerateArray()).GetProperty("project").GetString());
        Assert.Equal(["SoloLead"], byName.GetProperty("tones").EnumerateArray().Select(t => t.GetProperty("key").GetString()));
    }

    [Fact]
    public async Task Propose_tone_import_copies_the_tone_unchanged_as_one_undo_step()
    {
        var path = WriteProject("a.dcproj", "Song One", "CleanChorus", "$[35723]CHORUS");
        var f = new ChartProposalFixture();
        await using var rig = await McpTestRig.StartAsync(f, config: () => Recent(path));
        var source = await rig.ReadAsync("get_tone", new { key = "CleanChorus", project = path });

        var verdict = await rig.ReadAsync("propose_tone_import", new { project = path, key = "CleanChorus" });
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(verdict.GetProperty("id").GetString()!, f.Project, f.History));

        var copy = Assert.Single(f.Project.ToneDefinitions);
        Assert.Equal("CleanChorus", copy.Key);
        Assert.Equal("CleanChorus", source.GetProperty("name").GetString());
        Assert.True(RsToneJsonParser.TryParse(copy.Json, out var parsed));
        Assert.Equal(["$[35723]CHORUS"], parsed!.ToneDescriptors);
        f.History.Undo();
        Assert.Empty(f.Project.ToneDefinitions);

        var (text, isError) = await rig.CallAsync("propose_tone_import", new { project = path, key = "Nope" });
        Assert.True(isError, text);
    }
}
