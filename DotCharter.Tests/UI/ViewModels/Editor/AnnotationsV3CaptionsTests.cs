using DotCharter.Tests.Presentation.Dialogs;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     #1517, the v3 Annotations head: its Open / Resolved / All tabs count the project's annotations, follow a resolve
///     (one undo step) and its undo, and say which filter is on.
/// </summary>
public sealed class AnnotationsV3CaptionsTests
{
    [Fact]
    public void TheTabs_CountOpenResolvedAndAll_AndFollowAResolve()
    {
        var harness = new ChartEditHarness();
        var first = new ChartAnnotation { TimeMs = 1000, Text = "one" };
        harness.Project.Annotations.Add(first);
        harness.Project.Annotations.Add(new ChartAnnotation { TimeMs = 2000, Text = "two", Resolved = true });
        harness.Project.Annotations.Add(new ChartAnnotation { TimeMs = 3000, Text = "three" });
        var vm = new AnnotationsInspectorViewModel(harness.State, harness.History, harness.Editor, FakeLocalization.KeysOnly());

        Assert.Equal(("InspectorV3_Ann_Open(2)", "InspectorV3_Ann_Resolved(1)", "InspectorV3_Ann_All(3)"), Captions(vm));

        vm.ToggleAnnotationResolvedCommand.Execute(first);
        Assert.Equal(("InspectorV3_Ann_Open(1)", "InspectorV3_Ann_Resolved(2)", "InspectorV3_Ann_All(3)"), Captions(vm));
        harness.History.Undo();
        Assert.Equal(("InspectorV3_Ann_Open(2)", "InspectorV3_Ann_Resolved(1)", "InspectorV3_Ann_All(3)"), Captions(vm));
        Assert.False(harness.History.CanUndo);
    }

    [Theory]
    [InlineData(AnnotationsInspectorViewModel.ShowOpen, true, false, false, 2)]
    [InlineData(AnnotationsInspectorViewModel.ShowResolved, false, true, false, 1)]
    [InlineData(AnnotationsInspectorViewModel.ShowAll, false, false, true, 3)]
    public void EachTab_SaysItIsOn_AndListsItsAnnotations(int filter, bool open, bool resolved, bool all, int shown)
    {
        var harness = new ChartEditHarness();
        harness.Project.Annotations.Add(new ChartAnnotation { TimeMs = 1000, Text = "one" });
        harness.Project.Annotations.Add(new ChartAnnotation { TimeMs = 2000, Text = "two", Resolved = true });
        harness.Project.Annotations.Add(new ChartAnnotation { TimeMs = 3000, Text = "three" });
        var vm = new AnnotationsInspectorViewModel(harness.State, harness.History, harness.Editor, FakeLocalization.KeysOnly()) { FilterIndex = filter };

        Assert.Equal((open, resolved, all), (vm.IsShowingOpen, vm.IsShowingResolved, vm.IsShowingAll));
        Assert.Equal(shown, vm.VisibleAnnotations.Count);
    }

    private static (string, string, string) Captions(AnnotationsInspectorViewModel vm) => (vm.OpenCaption, vm.ResolvedCaption, vm.AllCaption);
}
