using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using DotCharter.Presentation.Fakes.Editor.InspectorV2;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI;
using DotCharter.UI.Controls.InspectorV3;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.Views.Editor;
using DotCharter.UI.Views.Editor.Inspector;
using DotCharter.UI.Views.Editor.InspectorV2;
using DotCharter.UI.Views.Editor.InspectorV3;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     Inspector v2 (#1470): every registered layout builds, attaches and measures non-zero for every fake
///     sound at a short, wide size and a tall, narrow one; switching layout in the host keeps what is
///     staged; keys pressed inside reach the shared view model; and in the app the picker swaps the Note
///     tab between Classic and the v2 host.
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorV2LayoutsUiPerfSmokeTests
{
    public static TheoryData<int, string, int, int> Cases()
    {
        var data = new TheoryData<int, string, int, int>();
        for (var i = 0; i < InspectorLayoutViews.All.Count; i++)
        {
            foreach (var variant in FakeInspectorSoundSource.Variants)
            {
                data.Add(i, variant.Name, 1040, 380);
                data.Add(i, variant.Name, 380, 900);
            }
        }
        return data;
    }

    private static InspectorSoundViewModel Vm(FakeInspectorSoundSource source) =>
        new(source, FakeLocalization.English(), TimeProvider.System);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task EveryLayout_BuildsAttachesAndMeasures_ForEverySound(int layout, string variant, int width, int height) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var source = FakeInspectorSoundSource.Variants.Single(v => v.Name == variant).Create();
            var view = InspectorLayoutViews.All[layout].Create();
            view.DataContext = Vm(source);
            var window = new Window { Width = width, Height = height, Content = view };
            window.Show();
            try
            {
                window.UpdateLayout();
                var name = $"{InspectorLayoutViews.All[layout].Option} / {variant} at {width}x{height}";
                Assert.True(view.Bounds is { Width: > 1, Height: > 1 }, $"{name} laid out as {view.Bounds}");
                // Several sounds and nothing selected show no board (the design's Move, Set on all and Next up sections).
                var board = view.GetVisualDescendants().OfType<InspectorV3Board>().FirstOrDefault();
                // Layout C drops its board when the board does not fit beside the table, and D when the body has no
                // height left for it under the table, as the design does.
                var boardless = view.GetVisualDescendants().OfType<InspectorV3DenseView>()
                    .Any(d => d is { IsHybrid: false, IsBeside: false } or { IsHybrid: true, ShowsBoard: false });
                if (source.Current.Kind is SoundKind.Note or SoundKind.Chord && !boardless)
                    Assert.True(board is { Bounds: { Width: > 1, Height: > 1 } }, $"{name}: the board measured {board?.Bounds}");
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    [Fact]
    public async Task SwitchingLayout_KeepsTheStagedEdits_AndTheNewLayoutShowsThem() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var vm = Vm(FakeInspectorSoundSource.Chord());
            var host = new InspectorV2Host { DataContext = vm, Active = InspectorLayoutViews.Options[0] };
            var window = new Window { Width = 1040, Height = 440, Content = host };
            window.Show();
            try
            {
                vm.Pick(new InspectorBoardPick(5, 3, Edit: true));
                var staged = vm.Edits.Count;
                Assert.True(staged > 0);

                var side = InspectorLayoutViews.Options.First(o => o.Dock == InspectorDock.Side);
                host.Active = side;
                window.UpdateLayout();
                Assert.Equal(staged, vm.Edits.Count);
                var view = host.ViewOf(side)!;
                Assert.True(view.IsVisible);
                Assert.Contains(host.ViewOf(InspectorLayoutViews.Options[0])!, host.HiddenSurfaces());
                var count = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "SoundFooterCount");
                Assert.True(count.IsEffectivelyVisible);
                Assert.Equal(vm.PendingSummary, count.Text);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    [Fact]
    public async Task AKeyPressedInsideTheHost_ReachesTheSharedViewModel() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var vm = Vm(FakeInspectorSoundSource.Chord());
            var host = new InspectorV2Host { DataContext = vm, Active = InspectorLayoutViews.Options[0] };
            var window = new Window { Width = 1040, Height = 440, Content = host };
            window.Show();
            try
            {
                vm.Pick(new InspectorBoardPick(5, 3, Edit: true));
                host.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                Assert.False(vm.HasPending);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    [Fact]
    public async Task InTheApp_ThePicker_SwapsTheNoteTabBetweenClassicAndV2() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var vm = (App.Services ?? throw new InvalidOperationException("the headless app session did not boot."))
                .GetRequiredService<InspectorViewModel>();
            vm.SelectedTabIndex = 0;
            var view = new InspectorView { DataContext = vm };
            var window = new Window { Width = 1040, Height = 440, Content = view };
            window.Show();
            try
            {
                var classic = vm.SoundV2.Layouts.Options.First(o => o.Key == InspectorLayoutKeys.Classic);
                vm.SoundV2.Layouts.Selected = vm.SoundV2.Layouts.Options.First(o => o.Key != InspectorLayoutKeys.Classic);
                window.UpdateLayout();
                var host = view.GetVisualDescendants().OfType<InspectorV2Host>().Single();
                Assert.True(vm.SoundV2.IsV2Shown);
                Assert.True(host.IsVisible);
                Assert.True(host.Bounds is { Width: > 1, Height: > 1 }, $"the v2 host laid out as {host.Bounds}");
                Assert.Equal(vm.SoundV2.Layouts.Active, host.Active);
                // only the picked layout is built.
                Assert.Equal(1, host.BuiltCount);
                Assert.NotNull(host.ViewOf(host.Shown));

                // Classic drops the v2 tree, host and all, and builds the classic Note tab in its place.
                vm.SoundV2.Layouts.Selected = classic;
                window.UpdateLayout();
                Assert.Empty(view.GetVisualDescendants().OfType<InspectorV2Host>());
                var sound = Assert.Single(view.GetVisualDescendants().OfType<SoundInspectorView>());
                Assert.True(sound.Bounds is { Width: > 1, Height: > 1 }, $"the classic Note tab laid out as {sound.Bounds}");
                Assert.True(vm.SoundV2.IsClassicShown);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
}
