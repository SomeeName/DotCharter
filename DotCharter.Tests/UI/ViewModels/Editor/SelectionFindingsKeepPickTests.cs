using DotCharter.Tests.UI.ViewModels.Panels;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>#1791: a late refresh of the issue list keeps the finding the user picked (by rule and target), and falls back to the first one only when it is gone.</summary>
public sealed class SelectionFindingsKeepPickTests
{
    [Fact]
    public void ALateRefresh_KeepsThePickedFinding_EvenWhenItsCountChanges()
    {
        var (findings, setRows, a, b) = Build();
        findings.Picked = findings.Rows[1];
        Assert.Equal("L02", findings.Picked!.Value.Code);

        setRows([Row(a, "L01"), Row(b, "L02") with { Count = 3, Detail = "- strings E, A" }]);

        Assert.Equal("L02", findings.Picked!.Value.Code);
    }

    [Fact]
    public void WhenThePickedFindingIsGone_TheFirstOneIsSelected()
    {
        var (findings, setRows, a, b) = Build();
        findings.Picked = findings.Rows[1];

        setRows([Row(a, "L01")]);

        Assert.Equal("L01", findings.Picked!.Value.Code);
    }

    private static InspectorFieldIssue Row(ArrangementIssue issue, string code) =>
        new(InspectorField.Fret, false, code, issue.Message, null) { Source = issue };

    private static (SelectionFindingsViewModel, Action<InspectorFieldIssue[]>, ArrangementIssue, ArrangementIssue) Build()
    {
        var f = new ChordLadderFixture();
        var a = new ArrangementIssue(ArrangementIssueType.ToneChangeOnNote, "A", 0, Note: new GuitarNote());
        var b = new ArrangementIssue(ArrangementIssueType.FingerMissingOnFrettedString, "B", 0, Chord: f.First);
        IReadOnlyList<InspectorFieldIssue> rows = [Row(a, "L01"), Row(b, "L02")];
        var sections = new SoundSectionsViewModel { Kind = SoundSelectionKind.Note };
        sections.ChooseCommand.Execute(SoundSection.Findings);
        var findings = new SelectionFindingsViewModel(() => rows, () => [a, b], f.Editor, f.History,
            FakeLocalization.English(), _ => { }, sections, (_, _) => { });
        return (findings, r => rows = r, a, b);
    }
}
