using Avalonia.Controls;
using DotCharter.Presentation.Shared;

namespace DotCharter.UI.Views.Shell;

/// <summary>The title bar's place switcher; <see cref="WindowChromeView" /> decides where it sits.</summary>
public partial class TitleBarPlacesView : UserControl
{
    public TitleBarPlacesView() => InitializeComponent();

    /// <summary>The pill's width with its labels showing, as last measured that way.</summary>
    internal double LabelledWidth { get; private set; }

    internal TitleBarPlacesMode Mode { get; private set; } = TitleBarPlacesMode.Centred;

    internal IReadOnlyList<TextBlock> Captions => [PlaceHomeCaption, PlaceLibraryCaption, PlaceChartCaption, PlaceRigCaption];

    /// <summary>What the divider adds in front of the pill, its margin included.</summary>
    internal double DividerWidth => PlacesDivider.Width + PlacesDivider.Margin.Left + PlacesDivider.Margin.Right;

    /// <summary>The pill's width as icons only, as last measured that way (0 until then).</summary>
    internal double IconsWidth { get; private set; }

    internal bool ShowsLabels => Mode is TitleBarPlacesMode.Centred or TitleBarPlacesMode.BesideMenu;

    /// <summary>Records the pill's width for the way it is showing now.</summary>
    internal void NotePillWidth()
    {
        if (PlacesPill.Bounds.Width <= 0) return;
        if (ShowsLabels) LabelledWidth = PlacesPill.Bounds.Width;
        else IconsWidth = PlacesPill.Bounds.Width;
    }

    internal void Apply(TitleBarPlacesMode mode)
    {
        Mode = mode;
        PlacesDivider.IsVisible = mode != TitleBarPlacesMode.Centred;
        foreach (var caption in Captions)
            caption.IsVisible = ShowsLabels;
    }
}
