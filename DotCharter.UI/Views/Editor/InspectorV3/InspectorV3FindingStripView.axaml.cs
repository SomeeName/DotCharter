using Avalonia.Controls;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>
///     The slim findings strip. Under <see cref="BesideWidth" /> its fixes sit under the text; wider, beside it.
/// </summary>
public partial class InspectorV3FindingStripView : UserControl
{
    /// <summary>From this width the fixes stand at the end of the finding's line.</summary>
    public const double BesideWidth = 700;

    public InspectorV3FindingStripView() => InitializeComponent();

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        var beside = e.NewSize.Width >= BesideWidth;
        Grid.SetRow(V3StripFixes, beside ? 0 : 1);
        Grid.SetColumn(V3StripFixes, beside ? 2 : 0);
        Grid.SetColumnSpan(V3StripFixes, beside ? 1 : 2);
    }
}
