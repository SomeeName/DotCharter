using Avalonia.Controls;
using Avalonia.Layout;
using DotCharter.Localization;
using DotCharter.Presentation.Fakes.Editor.InspectorV2;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.Views.Editor.InspectorV2;

namespace DotCharter.UI.Gallery.Pages.Inspector;

/// <summary>
///     The "Inspector v2" area: one page per layout in <see cref="InspectorLayoutViews" />, one variant per
///     fake sound (6/7/8-string guitar, 4/5-string bass, a finding, several sounds, nothing), each at the
///     dock's bench size: a short, wide bottom dock and a tall, narrow side panel.
/// </summary>
public static class InspectorV2Pages
{
    public static IReadOnlyList<GalleryPage> All { get; } = InspectorLayoutViews.All
        .Select(layout => new GalleryPage("Inspector v2", PageName(layout.Option),
            FakeInspectorSoundSource.Variants
                .Select(v => new GalleryVariant(v.Name, () => Frame(layout, v.Create())))
                .ToList()))
        .ToList();

    /// <summary>The bench size of a dock: bottom 1040 × 440, side 380 × 900.</summary>
    public static (double Width, double Height) BenchSize(InspectorDock dock) =>
        dock == InspectorDock.Bottom ? (1040, 440) : (380, 900);

    private static string PageName(InspectorLayoutOption option) => $"{option.Dock} {option.Key}";

    private static Control Frame(InspectorLayoutView layout, FakeInspectorSoundSource source)
    {
        var (width, height) = BenchSize(layout.Option.Dock);
        var view = layout.Create();
        view.DataContext = new InspectorSoundViewModel(source, LocalizationService.Instance, TimeProvider.System);
        var frame = new Border
        {
            Width = width,
            Height = height,
            Child = view,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        return new Panel { Children = { frame } };
    }
}
