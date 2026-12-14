using Avalonia.Automation;
using Avalonia.Controls;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>A finding box in the Song area; the missing END phrase's fix reads "Add END phrase", as the design words it.</summary>
public partial class InspectorV3SongFindingView : UserControl
{
    public InspectorV3SongFindingView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        var end = DataContext is IssueListRow { Issue.Code: "I26" };
        V3SongFindingFixText.IsVisible = !end;
        V3SongFindingAddEndText.IsVisible = end;
        AutomationProperties.SetName(V3SongFindingFix, (end ? V3SongFindingAddEndText : V3SongFindingFixText).Text);
    }
}
