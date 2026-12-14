using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.UI.Controls;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The Tone designer's gear picker (#6, #329, #1143), driven by real clicks and keys: closed it is a field that
///     takes no text; every click opens an empty, focused search box over the whole list; typing narrows by name
///     and by gear key; Enter or a click picks; Escape and a click elsewhere keep the old choice.
/// </summary>
[Collection("HeadlessUI")]
public sealed class ToneDesignerGearSearchUiPerfSmokeTests
{
    [Fact]
    public async Task TheClosedPicker_ShowsTheGear_IsNoTextField_AndBuildsNoListOnOpen() =>
        await InDesigner((view, window, vm) =>
        {
            var picker = OpenPicker(view);
            Assert.Null(picker.Popup);
            Assert.Empty(picker.GetVisualDescendants().OfType<TextBox>());
            Assert.Equal(PickedSlot(vm).SelectedOption.DisplayName, FieldText(picker));
            Assert.True(picker.Bounds.Width > 1 && picker.Bounds.Height >= 32, $"the gear picker laid out {picker.Bounds}");
            Assert.Equal(vm.Editor.SelectedGearSlot!.Label, AutomationProperties.GetName(picker));
            Assert.True(picker.ItemsSource!.Cast<object>().Count() > 20, "the picker is not over the whole gear family");
        });

    /// <summary>#1143: on an empty slot "(empty)" was the text of the field, so typing searched for "(empty)ch".</summary>
    [Fact]
    public async Task ClickingAnEmptySlot_OpensAnEmptyFocusedSearchBox_OverTheWholeList() =>
        await InDesigner((view, window, vm) =>
        {
            var slot = vm.Editor.GearSlots.First(s => !s.HasGear);
            vm.Editor.SelectedGearSlot = slot;
            HeadlessSettle.Settle(window);
            var picker = OpenPicker(view);
            Click(window, picker);

            AssertOpenAndEmpty(window, picker, slot);
            Assert.Equal(DotCharter.Localization.LocalizationService.Instance["GearPicker_Search"], picker.SearchBox!.PlaceholderText);
            Assert.Null(Shown(picker)[0].Gear);

            var target = slot.Options.First(o => o.Gear is not null);
            window.KeyTextInput(target.DisplayName);
            HeadlessSettle.Settle(window);
            Assert.Contains(target, Shown(picker));
            Assert.DoesNotContain(Shown(picker), o => o.Gear is null);
        });

    /// <summary>#1143: only the first click ever opened the list, so nothing else could be picked from it.</summary>
    [Fact]
    public async Task EveryClick_OpensTheListAgain_AfterAPick_AfterEmpty_AndAfterEscape() =>
        await InDesigner((view, window, vm) =>
        {
            var slot = vm.Editor.GearSlots.First(s => !s.HasGear);
            vm.Editor.SelectedGearSlot = slot;
            HeadlessSettle.Settle(window);
            var picker = OpenPicker(view);
            var gear = slot.Options.Where(o => o.Gear is not null).Take(2).ToList();
            foreach (var choice in new[] { gear[0], gear[1], slot.Options.Single(o => o.Gear is null), gear[0] })
            {
                Click(window, picker);
                AssertOpenAndEmpty(window, picker, slot);
                Click(window, Row(picker, choice));
                Assert.Same(choice, slot.SelectedOption);
                Assert.Equal(choice.DisplayName, FieldText(picker));
                Assert.False(picker.IsOpen, "a pick left the list open");

                Click(window, picker);
                AssertOpenAndEmpty(window, picker, slot);
                window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                HeadlessSettle.Settle(window);
                Assert.False(picker.IsOpen, "Escape left the list open");
                Assert.Same(choice, slot.SelectedOption);
            }

            Assert.True(view.IsEffectivelyVisible, "Escape closed the dialog with the list");
        });

    [Fact]
    public async Task Typing_NarrowsTheList_ByNameAndByKey_IgnoringCase() =>
        await InDesigner((view, window, vm) =>
        {
            var options = PickedSlot(vm).Options;
            var picker = OpenPicker(view);
            Click(window, picker);
            var word = options.Select(o => o.DisplayName).First(n => n.Length > 4 && n.Any(char.IsLetter) && n.Any(char.IsLower));
            var needle = word.Substring(1, 3).ToUpperInvariant();
            Type(window, picker, needle);
            var expected = options.Where(o => o.DisplayName.Contains(needle, StringComparison.OrdinalIgnoreCase)
                                              || o.SearchKey.Contains(needle, StringComparison.OrdinalIgnoreCase)).ToList();
            var shown = Shown(picker);
            Assert.True(shown.Count > 0 && shown.Count < options.Count, $"typing '{needle}' left {shown.Count} of {options.Count} entries");
            Assert.Equal(expected.Select(o => o.DisplayName).Order(), shown.Select(o => o.DisplayName).Order());

            // Text that is in gear keys but in no display name.
            var keyOnly = options.Where(o => o.SearchKey.Length > 0).Select(o => o.SearchKey)
                .SelectMany(k => Enumerable.Range(0, Math.Max(0, k.Length - 4)).Select(i => k.Substring(i, 5)))
                .First(s => !options.Any(o => o.DisplayName.Contains(s, StringComparison.OrdinalIgnoreCase)));
            Type(window, picker, keyOnly);
            shown = Shown(picker);
            Assert.True(shown.Count > 0, $"typing the key fragment '{keyOnly}' found nothing");
            Assert.All(shown, o => Assert.Contains(keyOnly, o.SearchKey, StringComparison.OrdinalIgnoreCase));
        });

    [Fact]
    public async Task ArrowsMove_EnterPicks_AndTheKeyboardOpensTheClosedField() =>
        await InDesigner((view, window, vm) =>
        {
            var slot = PickedSlot(vm);
            var picker = OpenPicker(view);
            Assert.True(picker.Focus(NavigationMethod.Tab), "the closed picker is no tab stop");
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            HeadlessSettle.Settle(window);
            AssertOpenAndEmpty(window, picker, slot);
            var start = picker.List!.SelectedIndex;
            window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            HeadlessSettle.Settle(window);
            Assert.Equal(start + 1, picker.List.SelectedIndex);
            var target = ((ChoiceRow)picker.List.SelectedItem!).Choice;
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            HeadlessSettle.Settle(window);
            Assert.Same(target, slot.SelectedOption);
            Assert.True(picker.IsFocused, "the focus did not come back to the field");

            // Typing on the closed field starts the search with that letter.
            var other = slot.Options.First(o => o.Gear is not null && !ReferenceEquals(o, target));
            window.KeyTextInput(other.DisplayName[..1]);
            HeadlessSettle.Settle(window);
            Assert.Equal(other.DisplayName[..1], picker.SearchBox!.Text);
            window.KeyTextInput(other.DisplayName[1..]);
            HeadlessSettle.Settle(window);
            Assert.Equal(other.DisplayName, picker.SearchBox.Text);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            HeadlessSettle.Settle(window);
            Assert.Contains(other.DisplayName, slot.SelectedOption.DisplayName, StringComparison.OrdinalIgnoreCase);
        });

    [Fact]
    public async Task ClickingAway_WithASearchTyped_KeepsTheOldChoice() =>
        await InDesigner((view, window, vm) =>
        {
            var slot = PickedSlot(vm);
            var before = slot.SelectedOption;
            var picker = OpenPicker(view);
            Click(window, picker);
            Type(window, picker, slot.Options.First(o => o.Gear is not null && !ReferenceEquals(o, before)).DisplayName);
            var away = new Point(window.Bounds.Width - 2, window.Bounds.Height - 2);
            window.MouseDown(away, MouseButton.Left);
            window.MouseUp(away, MouseButton.Left);
            HeadlessSettle.Settle(window);

            Assert.False(picker.IsOpen, "a click elsewhere left the list open");
            Assert.Same(before, slot.SelectedOption);
            Assert.Equal(before.DisplayName, FieldText(picker));
        });

    /// <summary>#329: the list is a Fire card the width of the field, with the picked gear marked and groups headed.</summary>
    [Fact]
    public async Task TheList_IsACardAsWideAsTheField_WithThePickedGearMarkedAndGroupsHeaded() =>
        await InDesigner((view, window, vm) =>
        {
            var picker = OpenPicker(view);
            Click(window, picker);
            var card = Assert.IsType<Border>(picker.Popup!.Child);
            Assert.True(card.Bounds.Width > 1 && card.Bounds.Height > 1, $"the list card laid out {card.Bounds}");
            Assert.Equal(picker.Bounds.Width, card.Bounds.Width, 1.0);
            Assert.True(picker.SearchBox!.Bounds is { Width: > 1, Height: > 1 }, $"the search box laid out {picker.SearchBox.Bounds}");

            var mark = Assert.Single(card.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>(), e => e.Name == "CurrentMark" && e.IsVisible);
            Assert.Equal(PickedSlot(vm).SelectedOption.DisplayName, mark.GetVisualParent()!.GetVisualChildren().OfType<TextBlock>().Single().Text);
            picker.List!.ScrollIntoView(0);
            HeadlessSettle.Settle(window);
            Assert.Contains(card.GetVisualDescendants().OfType<TextBlock>(), t => t.Name == "GroupHeading" && t.Bounds.Width > 1);
        });

    /// <summary>#329: the typed text is highlighted in the rows, and a search nothing matches says so and picks nothing.</summary>
    [Fact]
    public async Task Typing_HighlightsTheMatch_AndANoMatchSearchShowsTheEmptyState() =>
        await InDesigner((view, window, vm) =>
        {
            var slot = PickedSlot(vm);
            var before = slot.SelectedOption;
            var picker = OpenPicker(view);
            Click(window, picker);
            var needle = slot.Options.Select(o => o.DisplayName).First(n => n.Length > 4 && n.Any(char.IsLetter)).Substring(1, 3);
            Type(window, picker, needle);
            var card = picker.Popup!.Child!;
            Assert.Contains(card.GetVisualDescendants().OfType<TextBlock>().SelectMany(t => t.Inlines ?? []).OfType<Avalonia.Controls.Documents.Run>(),
                r => string.Equals(r.Text, needle, StringComparison.OrdinalIgnoreCase));

            Type(window, picker, "zzqqxx");
            Assert.Empty(Shown(picker));
            var empty = DotCharter.Localization.LocalizationService.Instance["GearPicker_NoMatch"];
            Assert.Contains(card.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == empty && t.Bounds.Width > 1);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            HeadlessSettle.Settle(window);
            Assert.Same(before, slot.SelectedOption);
        });

    /// <summary>#1151: a screen reader read the rows' class names.</summary>
    [Fact]
    public async Task TheGearRows_AndThePickersRows_HaveAccessibleNames() =>
        await InDesigner((view, window, vm) =>
        {
            var rows = view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "GearSlotList");
            Assert.Equal(vm.Editor.GearSlots.Select(s => $"{s.Label}: {s.GearDisplayName}"),
                vm.Editor.GearSlots.Select(s => PeerName(rows.ContainerFromItem(s)!)));
            var slot = PickedSlot(vm);
            var picker = OpenPicker(view);
            Click(window, picker);
            foreach (var choice in new[] { slot.Options[0], slot.Options[^1] }) Assert.Equal(choice.DisplayName, PeerName(Row(picker, choice)));
            Type(window, picker, "zzqqxx");
            Assert.Equal(new GearNoMatchChoice().DisplayName, PeerName(picker.List!.ContainerFromIndex(0)!));
        });

    /// <summary>#1151: the first row of a group was highlighted together with the group's heading.</summary>
    [Fact]
    public async Task TheHighlight_CoversTheRow_AndNotTheGroupHeadingAboveIt() =>
        await InDesigner((view, window, vm) =>
        {
            var slot = vm.Editor.GearSlots.First(s => s.Options.Any(o => o.GroupName.Length > 0) && s.SlotIndex > 0);
            vm.Editor.SelectedGearSlot = slot;
            HeadlessSettle.Settle(window);
            var picker = OpenPicker(view);
            Click(window, picker);
            var row = picker.List!.ItemsSource!.OfType<ChoiceRow>().First(r => r.Heading is not null);
            picker.List.SelectedItem = row;
            HeadlessSettle.Settle(window);
            var item = Row(picker, (ToneGearOption)row.Choice);
            HeadlessSettle.Settle(window);
            NarrowWidthLayout.Capture(window, "tone-picker");
            Assert.True(item.IsSelected);
            var heading = item.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "GroupHeading");
            var fill = Assert.IsAssignableFrom<IBrush>(item.FindResource("FireRowSelectedFill"));
            var painted = item.GetVisualDescendants().OfType<Control>()
                .Where(c => ReferenceEquals((c as Border)?.Background ?? (c as Avalonia.Controls.Presenters.ContentPresenter)?.Background, fill)).ToList();
            var highlight = Assert.Single(painted);
            var headingBottom = heading.TranslatePoint(new Point(0, heading.Bounds.Height), item)!.Value.Y;
            Assert.True(highlight.TranslatePoint(default, item)!.Value.Y >= headingBottom, "the highlight covers the group heading");
            Assert.Equal(item.Bounds.Width, highlight.Bounds.Width, 1.0);
            Assert.True(highlight.Bounds.Height >= 28, $"the highlight laid out {highlight.Bounds}");
        });

    /// <summary>#1151: undo through UI Automation, which takes no focus, left the list standing over rows that were loaded anew.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUndoWhileTheListIsOpen_ClosesIt(bool onTheReloadedRow) =>
        await InDesigner((view, window, vm) =>
        {
            vm.Editor.VolumeDb -= 3;
            vm.EndEditGesture(true);
            vm.Editor.SelectedGearSlot = vm.Editor.GearSlots[onTheReloadedRow ? 0 : 3];
            HeadlessSettle.Settle(window);
            var picker = OpenPicker(view);
            Click(window, picker);
            Assert.True(picker.IsOpen);
            vm.UndoCommand.Execute(null);
            HeadlessSettle.Settle(window);
            Assert.False(picker.IsOpen, "the undo left the gear list open");
        });

    /// <summary>#1151: a list whose row folds away goes with it, whatever folded it.</summary>
    [Fact]
    public async Task SelectingAnotherRowWhileTheListIsOpen_ClosesIt() =>
        await InDesigner((view, window, vm) =>
        {
            var picker = OpenPicker(view);
            Click(window, picker);
            vm.Editor.SelectedGearSlot = vm.Editor.GearSlots[3];
            HeadlessSettle.Settle(window);
            Assert.False(picker.IsOpen, "the list outlived its row");
        });

    /// <summary>#1151: with the list open the focus is in its search box, so the chord edits the search, also when it is empty.</summary>
    [Fact]
    public async Task CtrlZ_WhileTheListIsOpen_EditsTheSearch_AndNeverTheTone() =>
        await InDesigner((view, window, vm) =>
        {
            vm.Editor.VolumeDb -= 3;
            vm.EndEditGesture(true);
            var volume = vm.Editor.VolumeDb;
            var picker = OpenPicker(view);
            Click(window, picker);
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            HeadlessSettle.Settle(window);
            Assert.Equal(volume, vm.Editor.VolumeDb);
            Type(window, picker, "ch");
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            HeadlessSettle.Settle(window);
            Assert.NotEqual("ch", picker.SearchBox!.Text);
            Assert.Equal(volume, vm.Editor.VolumeDb);
            Assert.True(picker.IsOpen);

            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            HeadlessSettle.Settle(window);
            Assert.NotEqual(volume, vm.Editor.VolumeDb);
        });

    /// <summary>The wheel over the open list moves that list and nothing behind it, wherever in the card the pointer is.</summary>
    [Fact]
    public async Task TheWheelOverTheOpenList_ScrollsOnlyThatList() =>
        await InDesigner((view, window, vm) =>
        {
            vm.Editor.SelectedGearSlot = vm.Editor.GearSlots[6];
            HeadlessSettle.Settle(window);
            var picker = OpenPicker(view);
            var behind = picker.GetVisualAncestors().OfType<ScrollViewer>().ToList();
            var gearList = view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "GearSlotList");
            var page = behind.First(gearList.IsVisualAncestorOf);
            page.Offset = new Vector(0, (page.Extent.Height - page.Viewport.Height) / 2);
            HeadlessSettle.Settle(window);
            Assert.True(page.Offset.Y > 20, $"the gear list is not scrolled ({page.Offset.Y:0}), so nothing is tested");
            var before = behind.Select(s => s.Offset).ToList();
            Click(window, picker);
            Assert.True(picker.IsOpen);
            Assert.Equal(before, behind.Select(s => s.Offset));
            var (list, search) = (picker.List!, picker.SearchBox!);
            var own = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            var end = own.Extent.Height - own.Viewport.Height;

            own.Offset = new Vector(0, end / 2);
            Assert.True(Notch(list, -1) > 1, "the wheel did not scroll the open list down");
            Assert.True(Notch(list, 1) < -1, "the wheel did not scroll the open list up");
            Assert.Equal(0, Notch(search, -1));
            Assert.Equal(0, Notch(search, 1));
            own.Offset = new Vector(0, own.Extent.Height);
            HeadlessSettle.Settle(window);
            Assert.Equal(0, Notch(list, -1), 0.5);
            own.Offset = default;
            HeadlessSettle.Settle(window);
            Assert.Equal(0, Notch(list, 1));
            list.ScrollIntoView(list.ItemsSource!.OfType<ChoiceRow>().First(r => r.Heading is not null));
            HeadlessSettle.Settle(window);
            var heading = list.GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "GroupHeading" && t.Bounds.Width > 1);
            Notch(heading, 1, heading.FindAncestorOfType<ListBoxItem>());
            Type(window, picker, "zzqqxx");
            Notch(list, -1);
            Notch(list, 1);

            double Notch(Control over, int direction, Control? hitTarget = null)
            {
                var from = own.Offset.Y;
                PopupWheelUiPerfSmokeTests.Wheel(window, over, direction, hitTarget);
                Assert.True(picker.IsOpen, "the wheel closed the list");
                Assert.Equal(before, behind.Select(s => s.Offset));
                return own.Offset.Y - from;
            }
        });

    /// <summary>#1151: "Overdrive" was cut off. Every descriptor the app offers fits each of the three boxes.</summary>
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("ja-JP")]
    public async Task EveryDescriptor_FitsItsBox(string culture) =>
        await InDesigner((view, window, vm) =>
        {
            var localization = DotCharter.Localization.LocalizationService.Instance;
            var restore = localization.ConfiguredCulture;
            using var _ = new Restore(() =>
            {
                localization.SetConfiguredCulture(restore);
                System.Globalization.CultureInfo.CurrentUICulture = localization.Culture;
            });
            var boxes = view.GetVisualDescendants().OfType<ComboBox>().Where(c => ReferenceEquals(c.ItemsSource, vm.Editor.DescriptorOptions)).ToList();
            Assert.Equal(3, boxes.Count);
            var none = FakeLocalization.For(culture)["Dialog_Tones_DescriptorNone"];
            var names = vm.Editor.DescriptorOptions.Skip(1).Select(d => d.DisplayName).Append(none).ToList();
            vm.Editor.Descriptor1 = vm.Editor.Descriptor2 = vm.Editor.Descriptor3 = vm.Editor.DescriptorOptions.Single(d => d.DisplayName == "Special Effect");
            localization.SetConfiguredCulture(culture);
            HeadlessSettle.Settle(window);
            NarrowWidthLayout.Capture(window, $"tone-descriptors-{culture}");
            foreach (var box in boxes)
            {
                var shown = box.GetVisualDescendants().OfType<TextBlock>().First(t => t.IsEffectivelyVisible && t.Text == "Special Effect");
                var room = box.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().Last(p => p.IsVisualAncestorOf(shown)).Bounds.Width;
                foreach (var name in names)
                {
                    var ideal = new TextBlock { Text = name, FontSize = shown.FontSize, FontFamily = shown.FontFamily, FontWeight = shown.FontWeight };
                    ideal.Measure(Size.Infinity);
                    Assert.True(ideal.DesiredSize.Width <= room, $"'{name}' needs {ideal.DesiredSize.Width:0.0} px and has {room:0.0}");
                }
            }
        });

    private sealed class Restore(Action act) : IDisposable
    {
        public void Dispose() => act();
    }

    private static string PeerName(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetName();

    private static ToneGearSlot PickedSlot(ToneDesignerViewModel vm) =>
        Assert.IsType<ToneGearSlot>(vm.Editor.SelectedGearSlot);

    private static DeferredChoiceBox OpenPicker(Control view) =>
        view.GetVisualDescendants().OfType<DeferredChoiceBox>().Single(c => c.IsEffectivelyVisible);

    private static string? FieldText(DeferredChoiceBox picker) => picker.GetVisualDescendants().OfType<GearPickerField>().Single().Text;

    private static void AssertOpenAndEmpty(Window window, DeferredChoiceBox picker, ToneGearSlot slot)
    {
        Assert.True(picker.IsOpen, "the list did not open");
        Assert.True(string.IsNullOrEmpty(picker.SearchBox!.Text), $"the search box opened with '{picker.SearchBox.Text}' in it");
        Assert.Same(picker.SearchBox, window.FocusManager?.GetFocusedElement());
        Assert.Equal(slot.Options.Count, Shown(picker).Count);
    }

    private static void Click(Window window, Control target)
    {
        var point = target.TranslatePoint(new Point(20, target.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        HeadlessSettle.Settle(window);
    }

    /// <summary>Replaces what the search box holds with <paramref name="text" />, the way a user does: select all, type.</summary>
    private static void Type(Window window, DeferredChoiceBox picker, string text)
    {
        picker.SearchBox!.SelectAll();
        window.KeyTextInput(text);
        HeadlessSettle.Settle(window);
    }

    private static List<ToneGearOption> Shown(DeferredChoiceBox picker) =>
        picker.List!.ItemsSource!.OfType<ChoiceRow>().Select(r => r.Choice).OfType<ToneGearOption>().ToList();

    private static ListBoxItem Row(DeferredChoiceBox picker, ToneGearOption choice)
    {
        var row = picker.List!.ItemsSource!.OfType<ChoiceRow>().Single(r => ReferenceEquals(r.Choice, choice));
        picker.List.ScrollIntoView(row);
        picker.List.UpdateLayout();
        return Assert.IsType<ListBoxItem>(picker.List.ContainerFromItem(row));
    }

    private static Task InDesigner(Action<Control, Window, ToneDesignerViewModel> act) =>
        HeadlessSessionFixture.Dispatch(() => WithDesigner(act), CancellationToken.None);

    private static void WithDesigner(Action<Control, Window, ToneDesignerViewModel> act)
    {
        var project = SurfaceShowRewarmUiPerfSmokeTests.ToneProject(1, 2);
        var services = new ServiceCollection();
        services.AddSingleton<DialogsSlot>();
        services.AddScoped<IToneDesignerScreen>(_ => SurfaceShowRewarmUiPerfSmokeTests.ToneDesigner(project));
        using var provider = services.BuildServiceProvider();
        SurfaceShowRewarmUiPerfSmokeTests.WithDialogHost(provider, (host, window) =>
        {
            _ = host.ShowAsync<IToneDesignerScreen, bool>();
            HeadlessSettle.Settle(window);
            var view = host.OpenViews[^1];
            act(view, window, Assert.IsType<ToneDesignerViewModel>(view.DataContext));
            host.CloseTop();
            HeadlessSettle.Settle(window);
        });
    }
}
