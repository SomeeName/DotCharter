using Avalonia.Controls;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>The v3 Annotations area's detail; the text is written when its box loses focus, as on Enter.</summary>
public partial class InspectorV3AnnotationDetailView : UserControl
{
    public InspectorV3AnnotationDetailView()
    {
        InitializeComponent();
        V3AnnText.LostFocus += (_, _) => (DataContext as AnnotationsInspectorViewModel)?.CommitSelectedText();
    }
}
