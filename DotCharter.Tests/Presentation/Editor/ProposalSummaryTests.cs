using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Screens.Editor.Inspector;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Presentation.Editor;

/// <summary>
///     #1807: the AI proposal detail's readable summary groups a proposal's changes by kind and measure, and its author
///     reads as the app's name for a known MCP client id, else as the raw id.
/// </summary>
public sealed class ProposalSummaryTests
{
    private static readonly ChartArrangementTarget Lead = new(0, "Lead");

    [Theory]
    [InlineData("set-anchor", ProposalChangeKind.Fhp)]
    [InlineData("move-anchor", ProposalChangeKind.Fhp)]
    [InlineData("generate-fhp-range", ProposalChangeKind.Fhp)]
    [InlineData("edit-chord-template", ProposalChangeKind.ChordTemplates)]
    [InlineData("apply-chord-template", ProposalChangeKind.ChordTemplates)]
    [InlineData("set-chord-frets", ProposalChangeKind.Chords)]
    [InlineData("split-hand-shape", ProposalChangeKind.HandShapes)]
    [InlineData("stamp-section", ProposalChangeKind.Sections)]
    [InlineData("propagate-phrase", ProposalChangeKind.Sections)]
    [InlineData("add-event", ProposalChangeKind.Events)]
    [InlineData("set-tempo", ProposalChangeKind.TempoMap)]
    [InlineData("add-lyric", ProposalChangeKind.Lyrics)]
    [InlineData("add-tone-change", ProposalChangeKind.Tones)]
    [InlineData("create-link", ProposalChangeKind.Links)]
    [InlineData("ignore-finding", ProposalChangeKind.Findings)]
    [InlineData("refret", ProposalChangeKind.Notes)]
    [InlineData("set-bookmark", ProposalChangeKind.Other)]
    public void EachOpName_FallsInItsKind(string op, ProposalChangeKind kind) => Assert.Equal(kind, ProposalSummary.KindOf(op));

    [Fact]
    public void MixedSteps_GroupByKind_InFirstAppearanceOrder_WithTheMeasuresTheySpan()
    {
        var f = new ChartProposalFixture();
        // The fixture has a measure line every fourth beat: beat 4k starts measure k + 1.
        List<ChartOperationStep> steps =
        [
            new SetAnchorStep(Lead, null, ChartProposalFixture.At(28), 5, null),
            new StampSectionStep(Lead, ChartProposalFixture.At(8), "verse", null),
            new SetAnchorStep(Lead, null, ChartProposalFixture.At(16), 3, null),
            new DeleteChordTemplateStep(Lead, 4),
            new SetAnchorStep(Lead, null, ChartProposalFixture.At(32), 7, null),
            new StampSectionStep(Lead, ChartProposalFixture.At(8), "chorus", null)
        ];

        var groups = ProposalSummary.Group(ProposalSummary.Changes(steps, f.Project.Beats));

        Assert.Equal([ProposalChangeKind.Fhp, ProposalChangeKind.Sections, ProposalChangeKind.ChordTemplates], groups.Select(g => g.Kind));
        Assert.Equal(new ProposalChangeGroup(ProposalChangeKind.Fhp, 3, 5, 9, ChartProposalFixture.At(16)), groups[0]);
        Assert.Equal(new ProposalChangeGroup(ProposalChangeKind.Sections, 2, 3, 3, ChartProposalFixture.At(8)), groups[1]);
        Assert.Equal(new ProposalChangeGroup(ProposalChangeKind.ChordTemplates, 1, null, null, null), groups[2]);

        var localization = FakeLocalization.English();
        var jump = new RelayCommand(() => { });
        var lines = ProposalSummary.Lines(groups, localization, jump);
        Assert.Equal(["FHP anchors: 3 changes in m. 5–9", "Sections and phrases: 2 changes in m. 3", "Chord templates: 1 change"],
            lines.Select(l => l.Text));
        Assert.Equal([true, true, false], lines.Select(l => l.CanJump));
        Assert.All(lines, l => Assert.Same(jump, l.Jump));
    }

    [Fact]
    public void StepLines_AreOnePerStep_AndGoToTheStepsFirstPlace()
    {
        var f = new ChartProposalFixture();
        List<ChartOperationStep> steps = [new SetAnchorStep(Lead, null, ChartProposalFixture.At(16), 3, null), new DeleteChordTemplateStep(Lead, 4)];

        var lines = ProposalSummary.StepLines(steps, FakeLocalization.English(), f.Project.Beats, new RelayCommand(() => { }));

        Assert.Equal(2, lines.Count);
        Assert.Equal(ChartProposalFixture.At(16), lines[0].At);
        Assert.Null(lines[1].At);
        Assert.All(lines, l => Assert.False(string.IsNullOrWhiteSpace(l.Text)));
    }

    [Theory]
    [InlineData("claude-code", "Claude Code", true)]
    [InlineData("Claude-Code", "Claude Code", true)]
    [InlineData("claude-ai", "Claude Desktop", true)]
    [InlineData("codex-mcp-client", "Codex", true)]
    [InlineData("Visual Studio Code", "VS Code", true)]
    [InlineData("cursor-vscode", "Cursor", true)]
    [InlineData(" my-own-agent ", "my-own-agent", false)]
    [InlineData("", "", false)]
    [InlineData(null, "", false)]
    public void KnownClientIds_ReadAsTheAppsName_AnyOtherStaysRaw(string? id, string text, bool known) =>
        Assert.Equal(new ProposalAuthor(text, known), ProposalAuthor.Of(id));
}
