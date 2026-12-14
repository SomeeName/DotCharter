using Avalonia.Controls;
using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>The v3 Riff library's detail; the name is written when its box loses focus, as on Enter.</summary>
public partial class InspectorV3RiffDetailView : UserControl
{
    public InspectorV3RiffDetailView()
    {
        InitializeComponent();
        V3RiffName.LostFocus += (_, _) => (DataContext as PhraseCatalogViewModel)?.RenameSelectedCommand.Execute(null);
    }
}
