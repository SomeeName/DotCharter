using DotCharter.Presentation.Screens.Editor.InspectorV2;

namespace DotCharter.Tests.Presentation.Editor.InspectorV2;

/// <summary>The dock + layout picker: Classic by default, one saved choice per dock (a dock without one follows the other
///     dock's), an unknown saved key reads as Classic.</summary>
public sealed class InspectorLayoutChoiceTests
{
    private static readonly InspectorLayoutOption[] Built =
    [
        new(InspectorDock.Bottom, "A", "InspectorV2_Layout_BottomA"),
        new(InspectorDock.Side, "A", "InspectorV2_Layout_SideA")
    ];

    private sealed class MemoryStore : IInspectorLayoutStore
    {
        public Dictionary<InspectorDock, string> Saved { get; } = [];
        public string Load(InspectorDock dock) => Saved.GetValueOrDefault(dock, "");
        public void Save(InspectorDock dock, string key) => Saved[dock] = key;
    }

    private static InspectorLayoutChoice New(MemoryStore store) => new(Built, store, FakeLocalization.KeysOnly());

    [Fact]
    public void NothingSaved_IsClassic_OnBothDocks()
    {
        var choice = New(new MemoryStore());
        Assert.False(choice.IsV2);
        Assert.Equal(InspectorLayoutKeys.Classic, choice.Selected.Key);
        choice.SetDock(InspectorDock.Side);
        Assert.False(choice.IsV2);
    }

    [Fact]
    public void TheChoice_IsSavedPerDock()
    {
        var store = new MemoryStore();
        var choice = New(store);
        choice.Selected = choice.Options.Single(o => o.Key == "A");
        Assert.True(choice.IsV2);
        Assert.Equal("A", store.Saved[InspectorDock.Bottom]);

        choice.SetDock(InspectorDock.Side);
        choice.Selected = choice.Options.Single(o => o.Key == InspectorLayoutKeys.Classic);
        Assert.False(choice.IsV2);
        Assert.Equal(InspectorLayoutKeys.Classic, store.Saved[InspectorDock.Side]);

        choice.SetDock(InspectorDock.Bottom);
        Assert.Equal("A", choice.Selected.Key);
        Assert.Equal(new InspectorLayoutOption(InspectorDock.Bottom, "A", "InspectorV2_Layout_BottomA"), choice.Active);
    }

    [Fact]
    public void ADockWithNoChoiceOfItsOwn_StartsOnTheLayoutPickedOnTheOtherDock()
    {
        var store = new MemoryStore();
        var choice = New(store);
        choice.Selected = choice.Options.Single(o => o.Key == "A");

        choice.SetDock(InspectorDock.Side);

        Assert.True(choice.IsV2);
        Assert.Equal(new InspectorLayoutOption(InspectorDock.Side, "A", "InspectorV2_Layout_SideA"), choice.Active);
        Assert.False(store.Saved.ContainsKey(InspectorDock.Side));
    }

    [Fact]
    public void ASavedChoiceIsReadBack_AndAnUnknownOneReadsAsClassic()
    {
        var store = new MemoryStore();
        store.Saved[InspectorDock.Side] = "A";
        store.Saved[InspectorDock.Bottom] = "Z";
        var choice = New(store);
        Assert.False(choice.IsV2);
        choice.SetDock(InspectorDock.Side);
        Assert.True(choice.IsV2);
    }

    [Fact]
    public void TheOptions_AreClassicThenTheDocksBuiltLayouts()
    {
        var choice = New(new MemoryStore());
        Assert.Equal([InspectorLayoutKeys.Classic, "A"], choice.Options.Select(o => o.Key));
        Assert.All(choice.Options, o => Assert.Equal(InspectorDock.Bottom, o.Dock));
    }

    /// <summary>
    ///     Stands in for the layout combo above the Inspector's tabs: when its list is swapped it lets go of its item
    ///     (writes null back; Avalonia's binding swallows the throw) and then writes back the item it held, as
    ///     Avalonia's ComboBox does through its two-way SelectedItem binding.
    /// </summary>
    private static void BindAPicker(InspectorLayoutChoice choice)
    {
        var held = choice.Selected;
        choice.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(InspectorLayoutChoice.Selected) && choice.Selected is { } shown) held = shown;
            if (e.PropertyName != nameof(InspectorLayoutChoice.Options)) return;
            try
            {
                choice.Selected = null!;
            }
            catch (NullReferenceException)
            {
            }

            choice.Selected = held with { };
        };
    }

    [Fact]
    public void APickerWritingBackAsItsListIsSwapped_NeverSavesALayout()
    {
        var store = new MemoryStore();
        var choice = New(store);
        BindAPicker(choice);
        choice.Selected = choice.Options.Single(o => o.Key == "A");
        Assert.Equal("A", store.Saved[InspectorDock.Bottom]);

        // Settings saved Classic for the bottom dock; the Inspector shows it again
        store.Saved[InspectorDock.Bottom] = InspectorLayoutKeys.Classic;
        choice.Reload();
        Assert.Equal(InspectorLayoutKeys.Classic, store.Saved[InspectorDock.Bottom]);
        Assert.False(choice.IsV2);

        // moving to the side and back leaves both docks' choices alone
        choice.Selected = choice.Options.Single(o => o.Key == "A");
        choice.SetDock(InspectorDock.Side);
        choice.SetDock(InspectorDock.Bottom);
        Assert.False(store.Saved.ContainsKey(InspectorDock.Side));
        Assert.Equal("A", store.Saved[InspectorDock.Bottom]);
        Assert.Equal("A", choice.Selected.Key);
    }
}
