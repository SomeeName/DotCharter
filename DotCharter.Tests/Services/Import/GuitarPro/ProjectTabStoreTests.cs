using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Import.GuitarPro;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Services.Session;
using DotCharter.Tests.Presentation.Dialogs;
using DotCharter.Tests.Services.Editing.Proposals;
using DotCharter.Tone.Infrastructure.Storage;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Services.Import.GuitarPro;

/// <summary>
///     Stored tabs (#1642): an import keeps a copy of the file with the project and links each arrangement to it, a newer
///     import of the same file is the next version, the newest five stay, and it all survives a save. The re-import and
///     <c>diff_tab</c> reading the copy with the original gone is in <c>McpStoredTabTests</c>.
/// </summary>
public sealed class ProjectTabStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dc-stored-tabs-").FullName;

    public void Dispose() => BestEffortDelete.Directory(_dir);

    private string ProjectPath => Path.Combine(_dir, "song.dcproj");

    private sealed record Rig(ChartProposalFixture Fixture, GpImportApplier Applier, ChartEditHarness Edit);

    private Rig NewRig()
    {
        var fixture = new ChartProposalFixture();
        var edit = new ChartEditHarness();
        edit.State.ActiveProject = fixture.Project;
        edit.State.CurrentProjectPath = ProjectPath;
        var (maintenance, _) = UndoStepProxy.Create<ITestMaintenance>();
        var applier = new GpImportApplier(edit.State, edit.Editor, edit.Transport, new FakeConfigurationService(), maintenance,
            new FakeAppLogger(), FakeLocalization.English(), FixedChordNamingPolicy.Default);
        return new Rig(fixture, applier, edit);
    }

    private void Import(Rig rig, GpImportMode mode, string file, Arrangement? target = null, bool keep = true)
    {
        var importer = new GpImporter(TestChordNaming.Policy);
        var tracks = importer.GetAvailableTracks(file);
        var parsed = importer.ImportTracksWithMetadata(file, [.. tracks.Select(t => t.Id)]);
        rig.Applier.Apply(mode, file, [.. tracks.Select(t => new GpTrackTarget(t.Id, t.Name, target))], parsed, null, false, keepTabCopy: keep);
    }

    [Fact]
    public void AnImport_StoresTheCopy_AndLinksTheArrangementToItsTrack()
    {
        var rig = NewRig();
        var file = WriteTab("guitar.gp", "Lead", 5);

        Import(rig, GpImportMode.AddNew, file);

        var project = rig.Fixture.Project;
        var tab = Assert.Single(project.StoredTabs);
        var version = Assert.Single(tab.Versions);
        Assert.True(File.Exists(Path.Combine(_dir, ".dotcharter", "tabs", version.File.Replace('/', Path.DirectorySeparatorChar))));
        var link = Assert.Single(project.TabLinks);
        Assert.Equal((project.Arrangements.Last(a => a.Name == "Lead").Id, tab.Id, 1, 0), (link.ArrangementId, link.TabId, link.Version, link.TrackId));
    }

    [Fact]
    public void WithTheBoxOff_NothingIsStored()
    {
        var rig = NewRig();

        Import(rig, GpImportMode.AddNew, WriteTab("guitar.gp", "Lead", 5), keep: false);

        Assert.Empty(rig.Fixture.Project.StoredTabs);
        Assert.Empty(rig.Fixture.Project.TabLinks);
        Assert.False(Directory.Exists(Path.Combine(_dir, ".dotcharter", "tabs")));
    }

    [Fact]
    public void AGuitarFileAndABassFile_AreTwoEntries_EachArrangementLinkedToItsOwn()
    {
        var rig = NewRig();

        Import(rig, GpImportMode.AddNew, WriteTab("guitar.gp", "Lead", 5));
        Import(rig, GpImportMode.AddNew, WriteTab("bass.gp", "Bass", 3));

        var project = rig.Fixture.Project;
        Assert.Equal(["bass.gp", "guitar.gp"], project.StoredTabs.Select(t => t.FileName).Order());
        Assert.Equal(2, project.TabLinks.Select(l => l.TabId).Distinct().Count());
        Assert.Equal(project.StoredTabs.Single(t => t.FileName == "bass.gp").Id, project.TabLinks.Single(l => l.ArrangementId == project.Arrangements.Last(a => a.Name == "Bass").Id).TabId);
    }

    [Fact]
    public void ASecondImportOfTheSameFile_IsANewVersion_AndTheLinkMoves_AndOthersAreOffered()
    {
        var rig = NewRig();
        var file = WriteTab("guitar.gp", "Rhythm", 5);
        Import(rig, GpImportMode.AddNew, file);
        var project = rig.Fixture.Project;
        var lead = project.Arrangements.Single(a => a.Name == "Rhythm");
        var tabId = project.StoredTabs.Single().Id;
        var second = new Arrangement { Name = "Second" };
        project.Arrangements.Add(second);
        project.TabLinks.Add(new TabLink(ProjectTabStore.EnsureId(second), tabId, 1, 0, "Rhythm"));

        WriteTab("guitar.gp", "Rhythm", 7);
        Import(rig, GpImportMode.ReplaceNotes, file, lead);

        var tab = Assert.Single(project.StoredTabs);
        Assert.Equal([1, 2], tab.Versions.Select(v => v.Number));
        Assert.Equal(2, project.TabLinks.Single(l => l.ArrangementId == lead.Id).Version);
        var offer = rig.Applier.TakeTabOffer();
        Assert.Equal([second.Id], offer!.Others.Select(l => l.ArrangementId));
        Assert.Null(rig.Applier.TakeTabOffer());
    }

    [Fact]
    public void VersionsPastFive_AreDeleted_OldestFirst_AndNothingElseIsTouched()
    {
        var project = new ChartProject();
        var file = WriteTab("guitar.gp", "Lead", 5);
        var outside = Path.Combine(_dir, ".dotcharter", "tabs", "keep-me.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
        File.WriteAllText(outside, "mine");
        for (var i = 0; i < 7; i++) ProjectTabStore.Store(project, ProjectPath, file, new DateTime(2026, 12, 12, 10, 0, i, DateTimeKind.Utc));

        var tab = Assert.Single(project.StoredTabs);
        Assert.Equal([3, 4, 5, 6, 7], tab.Versions.Select(v => v.Number));
        var stored = Directory.GetFiles(Path.Combine(_dir, ".dotcharter", "tabs", tab.Id));
        Assert.Equal(5, stored.Length);
        Assert.True(File.Exists(outside));
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void DeletingOldVersions_KeepsTheNewestAndTheOnesAnArrangementReads()
    {
        var project = new ChartProject();
        var file = WriteTab("guitar.gp", "Lead", 5);
        for (var i = 0; i < 4; i++) ProjectTabStore.Store(project, ProjectPath, file, new DateTime(2026, 12, 12, 10, 0, i, DateTimeKind.Utc));
        var tab = project.StoredTabs.Single();
        project.TabLinks.Add(new TabLink("lead-id", tab.Id, 2, 0, "Lead"));

        var removed = ProjectTabStore.DeleteOldVersions(project, ProjectPath, tab.Id);

        Assert.Equal(2, removed);
        Assert.Equal([2, 4], tab.Versions.Select(v => v.Number));
    }

    [Fact]
    public void ARelativePathOutOfTheTabFolder_IsNeverDeleted()
    {
        var project = new ChartProject();
        var victim = Path.Combine(_dir, "precious.txt");
        File.WriteAllText(victim, "x");
        project.StoredTabs.Add(new StoredTab
        {
            Id = "t1", SourcePath = "a.gp",
            Versions = [new StoredTabVersion(1, "../../../precious.txt", DateTime.UtcNow, 1, false), new StoredTabVersion(2, "t1/b.gp", DateTime.UtcNow, 1, false)]
        });

        ProjectTabStore.DeleteOldVersions(project, ProjectPath, "t1");

        Assert.True(File.Exists(victim));
    }

    [Fact]
    public void TheCopyAndTheLinks_SurviveASaveAndReopen_AndAnOlderProjectWithOnlyAPathStillReads()
    {
        var rig = NewRig();
        Import(rig, GpImportMode.AddNew, WriteTab("guitar.gp", "Lead", 5));
        var project = rig.Fixture.Project;
        project.GpSourceFile = Path.Combine(_dir, "guitar.gp");

        var root = new XElement("root");
        RscpStoredTabs.Write(root, project);
        var reopened = new ChartProject();
        reopened.Arrangements.Add(new Arrangement { Name = "Lead", Id = project.Arrangements.Last(a => a.Name == "Lead").Id });
        RscpStoredTabs.Read(new XDocument(root), reopened);

        Assert.Equal(project.StoredTabs.Single().Id, reopened.StoredTabs.Single().Id);
        Assert.Equal(project.StoredTabs.Single().Versions, reopened.StoredTabs.Single().Versions);
        Assert.Equal(project.TabLinks, reopened.TabLinks);
        Assert.NotNull(ProjectTabStore.Resolve(reopened, ProjectPath, reopened.Arrangements[0]));

        var legacy = new ChartProject { GpSourceFile = Path.Combine(_dir, "guitar.gp") };
        Assert.Null(ProjectTabStore.Resolve(legacy, ProjectPath, null));
        Assert.Empty(new XElement("root").Elements());
        var untouched = new XElement("root");
        RscpStoredTabs.Write(untouched, legacy);
        Assert.Empty(untouched.Elements());
    }

    private static string StoredFile(string projectPath, StoredTab tab) =>
        Path.Combine(ProjectTabStore.TabsDirectory(projectPath), tab.Versions[0].File.Replace('/', Path.DirectorySeparatorChar));

    [Fact]
    public void SaveAs_TakesTheTabFolderToTheNewPlace_AndALostSaveTakesItBack()
    {
        var rig = NewRig();
        Import(rig, GpImportMode.AddNew, WriteTab("guitar.gp", "Lead", 5));
        var project = rig.Fixture.Project;
        var tab = project.StoredTabs.Single();
        var elsewhere = Path.Combine(_dir, "other", "copy.dcproj");

        using (var failed = new SaveAsMediaReferences(ProjectPath, elsewhere))
        {
            failed.Rebase(ChartProjectCloner.Clone(project));
            Assert.True(File.Exists(StoredFile(elsewhere, tab)));
        }

        Assert.False(File.Exists(StoredFile(elsewhere, tab)));
        using (var saved = new SaveAsMediaReferences(ProjectPath, elsewhere))
        {
            saved.Rebase(ChartProjectCloner.Clone(project));
            saved.Commit();
        }

        Assert.True(File.Exists(StoredFile(elsewhere, tab)));
        Assert.True(File.Exists(StoredFile(ProjectPath, tab)));
    }

    [Fact]
    public void ARenamedArrangement_KeepsItsTabLink()
    {
        var rig = NewRig();
        Import(rig, GpImportMode.AddNew, WriteTab("guitar.gp", "Lead", 5));
        var project = rig.Fixture.Project;
        var lead = project.Arrangements.Last(a => a.Name == "Lead");
        lead.Name = "Main riff";

        var resolved = ProjectTabStore.Resolve(project, ProjectPath, lead);

        Assert.NotNull(resolved);
        Assert.Equal(project.StoredTabs.Single().Id, resolved.Tab!.Id);
        Assert.Same(project.TabLinks.Single(), ProjectTabStore.LinkOf(project, lead));
        Assert.Null(ProjectTabStore.LinkOf(project, new Arrangement { Name = "Lead" }));
    }

    [Fact]
    public void AnOlderProjectsLinkByName_BecomesALinkById_OnLoad()
    {
        var project = new ChartProject();
        var lead = new Arrangement { Name = "Lead" };
        project.Arrangements.Add(lead);
        var root = new XElement("root", new XElement(RscpStoredTabs.RootElement, new XAttribute("v", "1"),
            new XElement("tab", new XAttribute("id", "t1"), new XAttribute("source", "a.gp"),
                new XElement("version", new XAttribute("n", 1), new XAttribute("file", "t1/a.gp"), new XAttribute("at", "2026-12-12T10:00:00.0000000Z"), new XAttribute("bytes", 5))),
            new XElement("link", new XAttribute("arrangement", "lead"), new XAttribute("tab", "t1"), new XAttribute("version", 1), new XAttribute("track", 0))));

        RscpStoredTabs.Read(new XDocument(root), project);

        Assert.NotEqual("", lead.Id);
        Assert.Equal(lead.Id, Assert.Single(project.TabLinks).ArrangementId);
    }

    [Fact]
    public void AProjectNeverSaved_KeepsItsCopyInTemp_AndTheFirstSaveWritesItIntoTheProject()
    {
        var rig = NewRig();
        rig.Edit.State.CurrentProjectPath = "";
        Import(rig, GpImportMode.AddNew, WriteTab("guitar.gp", "Lead", 5));
        var project = rig.Fixture.Project;
        var tab = Assert.Single(project.StoredTabs);
        var waiting = StoredFile("", tab);
        Assert.True(File.Exists(waiting));
        Assert.StartsWith(Path.GetTempPath(), waiting, StringComparison.OrdinalIgnoreCase);
        Assert.Single(project.TabLinks);

        using (var first = new SaveAsMediaReferences("", ProjectPath))
        {
            first.Rebase(ChartProjectCloner.Clone(project));
            first.Commit();
            first.Settle(rig.Edit.State, project);
        }

        Assert.True(File.Exists(StoredFile(ProjectPath, tab)));
        Assert.False(File.Exists(waiting));
        Assert.NotNull(ProjectTabStore.Resolve(project, ProjectPath, project.Arrangements.Last(a => a.Name == "Lead")));
    }

    [Fact]
    public void ALargeZipTab_IsStoredWithoutItsEmbeddedAudio()
    {
        var file = Path.Combine(_dir, "big.gp");
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
        {
            using (var score = new StreamWriter(zip.CreateEntry("Content/score.gpif").Open(), Encoding.UTF8)) score.Write("<GPIF/>");
            var audio = zip.CreateEntry("Content/Assets/track.mp3", CompressionLevel.NoCompression);
            using var stream = audio.Open();
            var block = new byte[1024 * 1024];
            new Random(1).NextBytes(block);
            for (var i = 0; i < 52; i++) stream.Write(block);
        }

        var plan = ProjectTabStore.Plan(file);
        var project = new ChartProject();
        var stored = ProjectTabStore.Store(project, ProjectPath, file, DateTime.UtcNow);

        Assert.True(plan is { StripsAudio: true, NeedsConfirm: false });
        Assert.True(stored!.Version.AudioStripped);
        Assert.True(stored.Version.Bytes < 1024 * 1024);
        using var copy = ZipFile.OpenRead(Path.Combine(_dir, ".dotcharter", "tabs", stored.Version.File.Replace('/', Path.DirectorySeparatorChar)));
        Assert.Equal(["Content/score.gpif"], copy.Entries.Select(e => e.FullName));
    }

    /// <summary>A two-bar tab with one track; <paramref name="fret" /> changes the notes so a newer file differs.</summary>
    private string WriteTab(string name, string track, int fret)
    {
        var gpif = $"""
            <GPIF>
              <Score><Title>Fixture</Title></Score>
              <MasterTrack><Tracks>0</Tracks></MasterTrack>
              <Tracks>
                <Track id="0"><Name>{track}</Name>
                  <Staves><Staff><Properties>
                    <Property name="Tuning"><Pitches>40 45 50 55 59 64</Pitches></Property>
                  </Properties></Staff></Staves>
                </Track>
              </Tracks>
              <MasterBars>
                <MasterBar><Time>4/4</Time><Bars>0</Bars></MasterBar>
              </MasterBars>
              <Bars><Bar id="0"><Voices>0 -1 -1 -1</Voices></Bar></Bars>
              <Voices><Voice id="0"><Beats>0 1</Beats></Voice></Voices>
              <Beats>
                <Beat id="0"><Rhythm ref="0" /><Notes>0</Notes></Beat>
                <Beat id="1"><Rhythm ref="0" /><Notes>1</Notes></Beat>
              </Beats>
              <Notes>
                <Note id="0"><Properties><Property name="String"><String>2</String></Property><Property name="Fret"><Fret>{fret}</Fret></Property></Properties></Note>
                <Note id="1"><Properties><Property name="String"><String>1</String></Property><Property name="Fret"><Fret>7</Fret></Property></Properties></Note>
              </Notes>
              <Rhythms><Rhythm id="0"><NoteValue>Half</NoteValue></Rhythm></Rhythms>
            </GPIF>
            """;
        var path = Path.Combine(_dir, name);
        File.Delete(path);
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        using var writer = new StreamWriter(zip.CreateEntry("Content/score.gpif").Open(), Encoding.UTF8);
        writer.Write(gpif);
        return path;
    }
}
