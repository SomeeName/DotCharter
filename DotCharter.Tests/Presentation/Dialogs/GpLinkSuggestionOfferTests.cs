using System.IO.Compression;
using System.Text;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Services.Editing.Linking;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Import.GuitarPro;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Tone.Infrastructure.Storage;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Presentation.Dialogs;

/// <summary>
///     A real Guitar Pro import, then the link offer: a two-track score whose first bar sits in a
///     repeat. The two-bar shared run ranks ahead of that repeat. Link All links only that two-bar
///     run as one undo step and leaves the single repeated bar for Review; Review opens the
///     manager with the suggestions, Skip links nothing, and only an add-new import is offered.
/// </summary>
public sealed class GpLinkSuggestionOfferTests : IDisposable
{
    private readonly string _tempDir = Directory.CreateTempSubdirectory("dotcharter-gplinks-").FullName;

    public void Dispose() => BestEffortDelete.Directory(_tempDir);

    private sealed class Harness
    {
        public Harness(Func<object, bool> answer)
        {
            var (maintenance, _) = UndoStepProxy.Create<ITestMaintenance>();
            Applier = new GpImportApplier(Edit.State, Edit.Editor, Edit.Transport, new FakeConfigurationService(), maintenance,
                new FakeAppLogger(), FakeLocalization.English(), FixedChordNamingPolicy.Default);
            Dialogs = new ScriptedDialogs(
                type => type == typeof(ILinkSuggestionsScreen)
                    ? new LinkSuggestionsViewModel(Edit.Services)
                    : new LinkGroupsViewModel(Edit.Services),
                screen => answer(screen));
            Offer = new GpLinkSuggestionOffer(Dialogs, Applier, Edit.Services);
        }

        public ChartEditHarness Edit { get; } = new();

        public GpImportApplier Applier { get; }

        public ScriptedDialogs Dialogs { get; }

        public GpLinkSuggestionOffer Offer { get; }

        public async Task ImportAsync(string path, bool techniqueOnly = false)
        {
            var vm = new GpImportViewModel(Applier, new FakeFileStorageService(), new FakeConfigurationService(), Edit.State,
                new FakeAppLogger(), FakeLocalization.English());
            vm.Configure(new GpImportRequest(path, new GpImporter(TestChordNaming.Policy).GetAvailableTracks(path)));
            if (techniqueOnly) vm.IsTechniqueOnlyMode = true;
            await ((IAsyncRelayCommand)vm.ImportCommand).ExecuteAsync(null);
            Assert.True(ChartEditHarness.Answer(vm.Result));
        }
    }

    private static bool Choose(object screen, LinkSuggestionsChoice choice)
    {
        switch (screen)
        {
            case LinkSuggestionsViewModel summary:
                (choice switch
                {
                    LinkSuggestionsChoice.LinkAll => summary.LinkAllCommand,
                    LinkSuggestionsChoice.Review => summary.ReviewCommand,
                    _ => summary.SkipCommand
                }).Execute(null);
                return true;
            case LinkGroupsViewModel manager:
                manager.CloseCommand.Execute(null);
                return true;
            default:
                return false;
        }
    }

    [Fact]
    public async Task Link_all_links_only_the_two_bar_run_and_leaves_the_single_bar_for_review()
    {
        var h = new Harness(screen => Choose(screen, LinkSuggestionsChoice.LinkAll));
        await h.ImportAsync(WriteScore());
        var project = h.Edit.Project;
        Assert.Equal(["Lead", "Rhythm"], project.Arrangements.Select(a => a.Name));
        var steps = h.Edit.History.GetUndoSteps().Count;

        var linked = await h.Offer.OfferAsync();

        Assert.Equal(1, linked);
        var summary = Assert.IsType<LinkSuggestionsViewModel>(Assert.Single(h.Dialogs.Opened));
        Assert.Equal("2 groups to link, 6 placements.", summary.Headline);
        Assert.Equal(steps + 1, h.Edit.History.GetUndoSteps().Count);
        var group = Assert.Single(project.LinkGroups);
        Assert.Equal(2, group.Placements.Count);
        Assert.All(group.Placements, p => Assert.Equal(8, p.EndPosition.BeatId - p.Position.BeatId));
        Assert.Equal([0, 0, 1], project.GpSourceBars.Select(b => b.WrittenBar));
        Assert.Equal("Linked 1 group of measures. One undo removes it. 1 single-bar suggestion left for you to link by hand in Review.",
            h.Edit.State.MainDisplayMessage);

        // The single bar is still offered in the linked-measures manager, for the charter to link by hand.
        var review = LinkSuggestionFinder.Find(project, project.Arrangements, null, LinkSuggestionFinder.RuleFor(h.Edit.Services.Config.LoadAppConfig()));
        var single = Assert.Single(review);
        Assert.Equal(1, single.MeasureCount);
        Assert.False(single.RequiresReview);

        h.Edit.History.Undo();
        Assert.Empty(project.LinkGroups);
    }

    [Fact]
    public async Task Review_opens_the_manager_with_every_suggestion_and_links_nothing()
    {
        var h = new Harness(screen => Choose(screen, LinkSuggestionsChoice.Review));
        await h.ImportAsync(WriteScore());

        Assert.Equal(0, await h.Offer.OfferAsync());

        var manager = Assert.IsType<LinkGroupsViewModel>(h.Dialogs.Opened[1]);
        Assert.Equal(2, manager.Suggestions.Count);
        Assert.Contains("M2–M3", manager.Suggestions[0].Detail, StringComparison.Ordinal);
        Assert.Empty(h.Edit.Project.LinkGroups);
    }

    [Fact]
    public async Task Skip_links_nothing_and_the_offer_is_made_once()
    {
        var h = new Harness(screen => Choose(screen, LinkSuggestionsChoice.Skip));
        await h.ImportAsync(WriteScore());

        Assert.Equal(0, await h.Offer.OfferAsync());
        Assert.Equal(0, await h.Offer.OfferAsync());

        Assert.Single(h.Dialogs.Opened);
        Assert.Empty(h.Edit.Project.LinkGroups);
    }

    [Fact]
    public async Task A_technique_only_import_offers_nothing()
    {
        var h = new Harness(screen => Choose(screen, LinkSuggestionsChoice.LinkAll));
        await h.ImportAsync(WriteScore());
        h.Applier.TakeLastImport();

        await h.ImportAsync(WriteScore(), techniqueOnly: true);

        Assert.Equal(0, await h.Offer.OfferAsync());
        Assert.Empty(h.Dialogs.Opened);
    }

    /// <summary>
    ///     Two tracks, three master bars; the first is a repeat played twice, so the score plays
    ///     bars 1, 1, 2. Both tracks carry the same notes.
    /// </summary>
    private string WriteScore()
    {
        const string gpif = """
            <GPIF>
              <Score><Title>Link Fixture</Title></Score>
              <MasterTrack>
                <Tracks>0 1</Tracks>
                <Automations>
                  <Automation><Type>Tempo</Type><Bar>0</Bar><Position>0</Position><Value>120 2</Value></Automation>
                </Automations>
              </MasterTrack>
              <Tracks>
                <Track id="0">
                  <Name>Lead</Name>
                  <Staves><Staff><Properties>
                    <Property name="Tuning"><Pitches>40 45 50 55 59 64</Pitches></Property>
                  </Properties></Staff></Staves>
                </Track>
                <Track id="1">
                  <Name>Rhythm</Name>
                  <Staves><Staff><Properties>
                    <Property name="Tuning"><Pitches>40 45 50 55 59 64</Pitches></Property>
                  </Properties></Staff></Staves>
                </Track>
              </Tracks>
              <MasterBars>
                <MasterBar><Time>4/4</Time><Repeat start="true" end="true" count="2" /><Bars>0 2</Bars></MasterBar>
                <MasterBar><Time>4/4</Time><Bars>1 3</Bars></MasterBar>
              </MasterBars>
              <Bars>
                <Bar id="0"><Voices>0 -1 -1 -1</Voices></Bar>
                <Bar id="1"><Voices>1 -1 -1 -1</Voices></Bar>
                <Bar id="2"><Voices>0 -1 -1 -1</Voices></Bar>
                <Bar id="3"><Voices>1 -1 -1 -1</Voices></Bar>
              </Bars>
              <Voices>
                <Voice id="0"><Beats>0 1</Beats></Voice>
                <Voice id="1"><Beats>2 3</Beats></Voice>
              </Voices>
              <Beats>
                <Beat id="0"><Rhythm ref="0" /><Notes>0</Notes></Beat>
                <Beat id="1"><Rhythm ref="0" /><Notes>1</Notes></Beat>
                <Beat id="2"><Rhythm ref="0" /><Notes>2</Notes></Beat>
                <Beat id="3"><Rhythm ref="0" /><Notes>3</Notes></Beat>
              </Beats>
              <Notes>
                <Note id="0"><Properties><Property name="String"><String>2</String></Property><Property name="Fret"><Fret>5</Fret></Property></Properties></Note>
                <Note id="1"><Properties><Property name="String"><String>2</String></Property><Property name="Fret"><Fret>7</Fret></Property></Properties></Note>
                <Note id="2"><Properties><Property name="String"><String>3</String></Property><Property name="Fret"><Fret>3</Fret></Property></Properties></Note>
                <Note id="3"><Properties><Property name="String"><String>1</String></Property><Property name="Fret"><Fret>2</Fret></Property></Properties></Note>
              </Notes>
              <Rhythms><Rhythm id="0"><NoteValue>Half</NoteValue></Rhythm></Rhythms>
            </GPIF>
            """;

        var path = Path.Combine(_tempDir, $"links-{Guid.NewGuid():N}.gp");
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        using var writer = new StreamWriter(zip.CreateEntry("Content/score.gpif").Open(), Encoding.UTF8);
        writer.Write(gpif);
        return path;
    }
}
