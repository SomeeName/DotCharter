using Avalonia.Controls;
using Avalonia.VisualTree;
using DotCharter.UI.Views.Editor.Inspector;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>
///     "Import…" beside Position &amp; fingering: opens the imported values of the selected note. The popup is not under
///     the Inspector in the visual tree, so the values are built on first open and read the Inspector's view model.
/// </summary>
public partial class InspectorV3ImportButton : UserControl
{
    public InspectorV3ImportButton() => InitializeComponent();

    /// <summary>The imported values' view, once the popup has opened.</summary>
    public SoundPlacementImportView? Values { get; private set; }

    private void OnOpening(object? sender, EventArgs e)
    {
        Values ??= new SoundPlacementImportView();
        Values.DataContext = this.FindAncestorOfType<InspectorView>()?.DataContext;
        V3ImportBody.Child ??= Values;
    }

    /// <summary>Opens the popup, as a click does; for tests.</summary>
    public void Open() => V3ImportButton.Flyout?.ShowAt(V3ImportButton);
}
