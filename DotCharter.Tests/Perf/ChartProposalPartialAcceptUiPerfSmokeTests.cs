using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;
using static DotCharter.Tests.Perf.ChartProposalsBlockUiPerfSmokeTests;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1589: a row of a chart-steps proposal offers "Choose steps": one checkbox per step, a note box that appears only for
///     an unticked step, and "Accept selected" beside Apply and Reject. Everything measures non-zero inside the block at a
///     narrow and a wide pane, in English, German and Japanese; Accept selected writes only the ticked steps. With
///     <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> and <c>DOTCHARTER_RIG_CAPTURE_DIR</c> the captures are written as PNGs.
/// </summary>
[Collection("HeadlessUI")]
public sealed class ChartProposalPartialAcceptUiPerfSmokeTests
{
    [Theory]
    [InlineData("en-US", 480)]
    [InlineData("en-US", 1100)]
    [InlineData("de-DE", 480)]
    [InlineData("de-DE", 1100)]
    [InlineData("ja-JP", 1100)]
    public async Task ChooseSteps_ShowsACheckboxPerStep_ANoteForTheUntickedOne_AndAcceptSelectedAppliesTheRest(string culture, int width) =>
        await HeadlessSessionFixture.Dispatch(() => InCulture(culture, () => WithProposals(width, 700, (window, vm, f, host, issues) =>
        {
            var lead = new ChartArrangementTarget(0, f.Arrangement.Name);
            var proposal = Held(host.Propose(f.Project, new ChartProposalRequest(ChartProposalFixture.Client, ChartProposalKind.Operations, -1, "", f.Project.GetRevision())
            {
                Operations = [new AddEventStep(lead, ChartProposalFixture.At(24), ["E3"]), new AddEventStep(lead, ChartProposalFixture.At(25), ["B0"]),
                    new AddEventStep(lead, ChartProposalFixture.At(26), ["B1"]),
                    new AddEventStep(lead, ChartProposalFixture.At(27), ["e0"]), new AddEventStep(lead, ChartProposalFixture.At(28), ["e1"])]
            }));
            var row = vm.Proposals.Rows.Single();
            HeadlessSettle.Settle(window);
            AssertLaidOut(Named(issues, "ProposalChooseSteps"), "Choose steps");
            Assert.False(Named(issues, "ProposalApplySelected").IsVisible, "Accept selected shows before the steps are open");

            vm.Proposals.ToggleStepsCommand.Execute(row);
            HeadlessSettle.Settle(window);
            var kept = issues.GetVisualDescendants().OfType<CheckBox>().Where(c => c.Name == "ProposalStepKept").ToList();
            Assert.Equal(5, kept.Count);
            foreach (var box in kept) AssertLaidOut(box, "a step's checkbox");
            Assert.False(Named(issues, "ProposalDetail").IsVisible, "the summary list of steps shows beside the checkbox list");
            Assert.All(issues.GetVisualDescendants().OfType<TextBox>().Where(t => t.Name == "ProposalStepNote"), t => Assert.False(t.IsVisible));

            row.Choices!.Steps[1].IsKept = false;
            row.Choices.Steps[1].Note = "wrong chorus";
            HeadlessSettle.Settle(window);
            var note = issues.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "ProposalStepNote" && t.IsVisible);
            AssertLaidOut(note, "the note box of the unticked step");
            var accept = Named(issues, "ProposalApplySelected");
            Assert.Contains("4", ((Button)accept).Content?.ToString());
            AssertLaidOut(accept, "Accept selected");
            var frame = NarrowWidthLayout.Named<Border>(issues, "ProposalsFrame");
            var (_, frameRight) = NarrowWidthLayout.Span(frame, issues);
            Assert.True(NarrowWidthLayout.Span(accept, issues).Right <= frameRight + 0.5, "Accept selected runs out of the block");
            Assert.True(NarrowWidthLayout.Span(note, issues).Right <= frameRight + 0.5, "the note box runs out of the block");
            // Nothing clipped: every checkbox and the note box sit inside the visible frame, and the only scrollable ancestor is the block's.
            var frameBottom = frame.TranslatePoint(new Point(0, frame.Bounds.Height), issues)?.Y ?? 0;
            foreach (var c in kept.Cast<Control>().Append(note))
                Assert.True((c.TranslatePoint(new Point(0, c.Bounds.Height), issues)?.Y ?? 0) <= frameBottom + 0.5, "a step or its note is clipped by the block");
            Assert.All(kept.Select(c => c.Bounds.Height), h => Assert.True(h <= 40, $"a step row is {h}px, not compact"));
            Assert.Single(note.GetVisualAncestors().OfType<ScrollViewer>(),
                s => s.VerticalScrollBarVisibility != Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
            NarrowWidthLayout.Capture(window, $"i1589-choose-steps-{width}-{culture}");

            var before = f.Arrangement.EventPoints.Count;
            vm.Proposals.ApplySelectedCommand.Execute(row);
            HeadlessSettle.Settle(window);
            Assert.Equal(before + 4, f.Arrangement.EventPoints.Count);
            var done = host.List().Single(p => p.Id == proposal.Id);
            Assert.Equal([1, 3, 4, 5], done.Partial!.Landed);
            Assert.Equal("wrong chorus", Assert.Single(done.Partial.Dropped).Note);
        })), CancellationToken.None);

    private static Control Named(Control root, string name) =>
        root.GetVisualDescendants().OfType<Control>().First(c => c.Name == name);
}
