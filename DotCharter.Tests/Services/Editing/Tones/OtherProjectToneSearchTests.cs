using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Tones;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Tests.Services.Editing.Proposals;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tests.Services.Editing.Tones;

/// <summary>#1602: the tones of other projects found by name and by character, read-only, and copied into the open project as one undo step.</summary>
public sealed class OtherProjectToneSearchTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dc-1602-" + Guid.NewGuid().ToString("N"));

    public OtherProjectToneSearchTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private static ToneDefinition Tone(string key, string name, params string[] descriptors)
    {
        var tone = RsToneAuthoring.CreateDefaultTone(key, name, RsGearCatalog.Shared) with { ToneDescriptors = descriptors };
        return new ToneDefinition { Key = key, Name = name, Json = RsToneJsonWriter.Write(tone) };
    }

    private KnownProject Write(string file, string song, string arrangement, params ToneDefinition[] tones)
    {
        var project = new ChartProject();
        project.Chart.SongName = song;
        project.Arrangements.Add(new Arrangement { Name = arrangement, ToneBase = tones[0].Key });
        foreach (var tone in tones) project.ToneDefinitions.Add(tone);
        var path = Path.Combine(_dir, file);
        new RscpChartSerializer().Save(path, project);
        return new KnownProject(path, file);
    }

    [Fact]
    public void TwoProjects_AreFoundByName_AndByCharacter_WithTheirSongAndChain_AndNothingIsWritten()
    {
        var first = Write("first.dcproj", "Song One", "Rhythm", Tone("CleanChorus", "Clean Chorus", "$[35723]CHORUS", "$[35720]CLEAN"));
        var second = Write("second.dcproj", "Song Two", "Lead", Tone("LeadDrive", "Lead Drive", "$[35724]LEAD"), Tone("BassThump", "Bass", "$[35715]BASS"));
        var before = File.ReadAllBytes(first.Path);

        var chorus = OtherProjectToneSearch.Search([first, second], null, "chorus");
        var byName = OtherProjectToneSearch.Search([first, second], "drive", null);
        var bass = OtherProjectToneSearch.Search([first, second], null, "bass");

        var hit = Assert.Single(chorus.Hits);
        Assert.Equal("CleanChorus", hit.Tone.Key);
        Assert.Equal("Song One", hit.Song);
        Assert.Equal(["Rhythm"], hit.UsedBy);
        Assert.Contains("Chorus", hit.Descriptors);
        Assert.NotEmpty(hit.Chain);
        Assert.Equal("LeadDrive", Assert.Single(byName.Hits).Tone.Key);
        Assert.Equal("BassThump", Assert.Single(bass.Hits).Tone.Key);
        Assert.Empty(chorus.Notes);
        Assert.Equal(before, File.ReadAllBytes(first.Path));
    }

    [Fact]
    public void ABrokenOrMissingProject_IsSkippedWithANote_AndTheRestIsStillSearched()
    {
        var good = Write("good.dcproj", "Song", "Lead", Tone("Chorusy", "Chorusy", "$[35723]CHORUS"));
        var broken = Path.Combine(_dir, "broken.dcproj");
        File.WriteAllText(broken, "this is not a project");

        var found = OtherProjectToneSearch.Search([new KnownProject(broken, "broken"), new KnownProject(Path.Combine(_dir, "gone.dcproj"), "gone"), good], null, "chorus");

        Assert.Equal("Chorusy", Assert.Single(found.Hits).Tone.Key);
        Assert.Equal(["broken", "gone"], found.Notes.Select(n => n.ProjectPath).Order());
        Assert.All(found.Notes, n => Assert.NotEmpty(n.Reason));
    }

    [Fact]
    public void TheOpenProject_IsNotSearched()
    {
        var open = Write("open.dcproj", "Song", "Lead", Tone("Chorusy", "Chorusy", "$[35723]CHORUS"));

        Assert.Empty(OtherProjectToneSearch.Search([open], null, "chorus", open.Path).Hits);
    }

    [Fact]
    public void ImportingAFoundTone_CopiesItUnchanged_AsOneUndoStep()
    {
        var other = Write("other.dcproj", "Song", "Lead", Tone("CleanChorus", "Clean Chorus", "$[35723]CHORUS"));
        var found = Assert.Single(OtherProjectToneSearch.Search([other], null, "chorus").Hits).Tone;
        var f = new ChartProposalFixture();

        var verdict = f.Host.Propose(f.Project, new ChartProposalRequest(ChartProposalFixture.Client, ChartProposalKind.ToneCreate, -1, "", 0)
        {
            Tone = new ToneProposalRequest(found.Key) { Import = found }
        });
        Assert.Empty(verdict.Rejections);
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(verdict.Proposal!.Id, f.Project, f.History));

        var copy = Assert.Single(f.Project.ToneDefinitions);
        Assert.Equal((found.Key, found.Name, found.Json), (copy.Key, copy.Name, copy.Json));
        f.History.Undo();
        Assert.Empty(f.Project.ToneDefinitions);
    }

    [Fact]
    public void ImportingAKeyTheProjectHas_IsRefused()
    {
        var other = Write("other.dcproj", "Song", "Lead", Tone("CleanChorus", "Clean Chorus", "$[35723]CHORUS"));
        var found = Assert.Single(OtherProjectToneSearch.Search([other], null, "chorus").Hits).Tone;
        var f = new ChartProposalFixture();
        f.Project.ToneDefinitions.Add(Tone("CleanChorus", "Mine"));

        var verdict = f.Host.Propose(f.Project, new ChartProposalRequest(ChartProposalFixture.Client, ChartProposalKind.ToneCreate, -1, "", 0)
        {
            Tone = new ToneProposalRequest(found.Key) { Import = found }
        });

        Assert.NotEmpty(verdict.Rejections);
    }
}
