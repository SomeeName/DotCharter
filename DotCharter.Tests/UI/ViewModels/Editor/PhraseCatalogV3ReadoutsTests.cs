using DotCharter.Services.Editing.Catalog;
using DotCharter.UI.Controls.InspectorV3;
using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     The v3 Riff library's readouts (#1517) in the design's words: the library's size whatever the find box filters,
///     the selected riff's length, its content without the length, its source as "arrangement · tuning · capo N", the fit
///     verdict as a tag, and that each follows the selection. Also the preview's geometry: the high string on top and the
///     riff's length spanning the lines.
/// </summary>
public sealed class PhraseCatalogV3ReadoutsTests
{
    [Fact]
    public void TheLibrarySize_CountsEveryRiff_WhateverTheFindBoxShows()
    {
        var (vm, _) = Create();
        Assert.Equal("2", vm.LibraryCount);

        vm.SearchText = "solo";

        Assert.Single(vm.Entries);
        Assert.Equal("2", vm.LibraryCount);
    }

    [Fact]
    public void TheSelectedRiff_ReadsLengthContentSourceAndFit_InTheDesignsWords()
    {
        var (vm, _) = Create();
        vm.SelectedEntry = vm.Entries.Single(e => e.Id == "solo");

        Assert.Equal("3 beats", vm.SelectedLength);
        Assert.Equal("2 notes · 1 chord · 0 hand shapes · 1 anchor", vm.SelectedContent);
        Assert.Equal("Lead · E A D G B e · capo 2", vm.SelectedSource);
        Assert.False(vm.CompatibilityIsProblem);
        Assert.Equal("Fits this arrangement", vm.FitText);
    }

    [Fact]
    public void Picking_AnotherRiff_RaisesEveryReadout()
    {
        var (vm, _) = Create();
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.SelectedEntry = vm.Entries.Single(e => e.Id == "intro");

        Assert.Contains(nameof(PhraseCatalogViewModel.SelectedLength), raised);
        Assert.Contains(nameof(PhraseCatalogViewModel.SelectedContent), raised);
        Assert.Contains(nameof(PhraseCatalogViewModel.SelectedSource), raised);
        Assert.Contains(nameof(PhraseCatalogViewModel.FitText), raised);
        Assert.Equal("0 notes · 0 chords · 0 hand shapes · 0 anchors", vm.SelectedContent);
    }

    [Fact]
    public void ThePreview_PutsTheHighStringOnTop_AndSpansTheRiffsLength()
    {
        Assert.True(InspectorV3RiffPreview.YOf(5, 6, 92) < InspectorV3RiffPreview.YOf(0, 6, 92));
        Assert.Equal(InspectorV3RiffPreview.YOf(5, 6, 92) - InspectorV3RiffPreview.YOf(4, 6, 92),
            InspectorV3RiffPreview.YOf(1, 6, 92) - InspectorV3RiffPreview.YOf(0, 6, 92), 6);
        var start = InspectorV3RiffPreview.XOf(0, 8, 240);
        var middle = InspectorV3RiffPreview.XOf(4, 8, 240);
        var end = InspectorV3RiffPreview.XOf(8, 8, 240);
        Assert.Equal(middle - start, end - middle, 6);
        Assert.Equal(end, InspectorV3RiffPreview.XOf(12, 8, 240)); // past the end stays at the end
    }

    /// <summary>#1517 review finding 22: two sounds close together on one string print as two numbers side by side,
    /// never one over the other (which read as "C10": the edge of a 0 under a 10).</summary>
    [Fact]
    public void ThePreview_KeepsCloseNumbersOnAStringApart_AndLeavesOtherStringsAlone()
    {
        var lefts = InspectorV3RiffPreview.Lefts([(2, 40, 7), (2, 43, 14), (3, 43, 7), (2, 100, 7)]);
        Assert.Equal(40, lefts[0]);
        Assert.True(lefts[1] >= lefts[0] + 7 + 4, $"the 10 starts at {lefts[1]}, inside the 0 ending at {lefts[0] + 7}");
        Assert.Equal(43, lefts[2]);
        Assert.Equal(100, lefts[3]);
    }

    private static (PhraseCatalogViewModel Vm, StubCatalog Catalog) Create()
    {
        var catalog = new StubCatalog();
        var solo = new ClipboardPayload
        {
            Notes = [new GuitarNote { Position = new FractionalPosition(0), StringIndex = 5, Fret = 12 }, new GuitarNote { Position = new FractionalPosition(1), Fret = 3 }],
            Chords = [new Chord { Position = new FractionalPosition(3) }],
            Anchors = [new FretAnchor { Position = new FractionalPosition(0), Fret = 10 }]
        };
        catalog.Store.Add(Entry("solo", "Solo run", solo));
        catalog.Store.Add(Entry("intro", "Intro lick", new ClipboardPayload()));
        var vm = new PhraseCatalogViewModel(catalog, null!, null!, null!, new ProjectState(), FakeLocalization.English(), action => action());
        vm.EnsureLoaded();
        return (vm, catalog);
    }

    private static PhraseCatalogEntry Entry(string id, string name, ClipboardPayload payload) => new()
    {
        Id = id,
        Name = name,
        Source = new PhraseSourceContext { ArrangementName = "Lead", Capo = 2, TuningNames = ["E", "A", "D", "G", "B", "e"] },
        Payload = payload,
        CreatedUtc = DateTime.UtcNow
    };

    private sealed class StubCatalog : IPhraseCatalogService
    {
        public List<PhraseCatalogEntry> Store { get; } = [];
        public event Action? CatalogChanged;
        public IReadOnlyList<PhraseCatalogEntry> Entries => Store;
        public string StorageDirectory => "";
        public PhraseCatalogEntry? Add(string name, Arrangement source, IEnumerable<GuitarNote> notes,
            IEnumerable<Chord> chords, IEnumerable<HandShape> handShapes, IEnumerable<FretAnchor> anchors) => null;
        public PhraseCatalogEntry? FindByName(string name) => Store.FirstOrDefault(e => e.Name == name);
        public bool Rename(PhraseCatalogEntry entry, string newName) => false;
        public bool Remove(PhraseCatalogEntry entry)
        {
            CatalogChanged?.Invoke();
            return Store.Remove(entry);
        }
        public void InvalidateCache() { }
    }
}
