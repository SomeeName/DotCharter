using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Perf.InspectorCapture;
using DotCharter.Tests.Services.Editing.Proposals;
using DotCharter.UI.Views.Editor.InspectorV3;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1807: in the new inspector's Issues area (a v3 layout: the list and the detail side by side on the bottom dock,
///     the detail under the list on the side dock), an AI proposal is a line of the findings list, not a block of its own
///     above it. Picking the line puts its detail where a finding's detail goes: the changes summed up by kind and
///     measure, "Show all N", Apply / Reject, then the reason box. Every summary line, change line and the buttons lie
///     inside the detail card, and picking a finding gives the card back to the finding.
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorV3ProposalsUiPerfSmokeTests
{
    [Theory]
    [InlineData(InspectorDock.Bottom, 1150, 620, "en-US")]
    [InlineData(InspectorDock.Side, 380, 820, "en-US")]
    [InlineData(InspectorDock.Bottom, 1150, 620, "de-DE")]
    [InlineData(InspectorDock.Side, 380, 820, "de-DE")]
    [InlineData(InspectorDock.Bottom, 1150, 620, "ja-JP")]
    [InlineData(InspectorDock.Side, 380, 820, "ja-JP")]
    public async Task AProposalLine_OpensItsSummaryAndButtons_InTheDetailCard(InspectorDock dock, int width, int height, string culture) =>
        await HeadlessSessionFixture.Dispatch(() => ChartProposalsBlockUiPerfSmokeTests.InCulture(culture,
            () => ChartProposalsBlockUiPerfSmokeTests.WithProposals(width, height, (window, vm, f, host, _) =>
            {
                var layouts = vm.SoundV2.Layouts;
                var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
                try
                {
                    layouts.SetDock(dock);
                    layouts.Selected = layouts.Options.First(o => o.Key == "A");
                    HoldForty(f, host);
                    HeadlessIssuePass.Refresh(vm);
                    vm.Issues.V3.Rebuild();
                    HeadlessSettle.Settle(window);
                    var tag = $"{(dock == InspectorDock.Bottom ? "wide" : "narrow")}-{width}-{culture}";
                    NarrowWidthLayout.Capture(window, $"v3-issues-proposal-{tag}");

                    var area = window.GetVisualDescendants().OfType<InspectorV3IssuesView>().Single();
                    var row = vm.Proposals.Rows.Single();
                    Assert.True(row.Changes.Count >= 36, $"only {row.Changes.Count} of the forty changes were held");
                    Assert.True(vm.Issues.V3.Lines.Any(l => l.IsFinding), "the fixture chart has no findings to stand beside the proposal");
                    var line = Named<Button>(area, "V3ProposalRow");
                    AssertLaidOut(line, "the proposal's line in the list");
                    var listCard = Named<Control>(area, "V3IssuesListCard");
                    AssertWithin(line, listCard, area, "the proposal's line");

                    line.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    HeadlessSettle.Settle(window);
                    NarrowWidthLayout.Capture(window, $"v3-issues-proposal-selected-{tag}");
                    var detail = Named<Control>(area, "V3ProposalDetail");
                    AssertLaidOut(detail, "the proposal's detail");
                    Assert.Contains(detail.GetVisualAncestors(), a => a is ContentControl { Name: "V3IssuesBesideHost" or "V3IssuesProposalInlineHost" });
                    Assert.DoesNotContain(area.GetVisualDescendants(), c => c is InspectorV3IssueDetailView { IsEffectivelyVisible: true });
                    var card = (Control?)detail.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault() ?? detail;
                    var groups = Named<Control>(area, "V3ProposalGroups");
                    var buttons = Named<Control>(area, "V3ProposalButtons");
                    var reason = Named<TextBox>(area, "V3ProposalReason");
                    AssertLaidOut(groups, "the summary");
                    AssertLaidOut(Named<Button>(area, "V3ProposalShowAll"), "Show all");
                    AssertLaidOut(Named<Button>(area, "V3ProposalApply"), "Apply");
                    AssertLaidOut(Named<Button>(area, "V3ProposalReject"), "Reject");
                    AssertLaidOut(reason, "the reason box");
                    Assert.True(Bottom(groups, area) <= Top(buttons, area) + 0.5, "the buttons sit above the summary");
                    Assert.True(Bottom(buttons, area) <= Top(reason, area) + 0.5, "the reason box sits above the buttons");
                    foreach (var part in Parts(area, "V3ProposalGroupText", "V3ProposalShowAll", "V3ProposalButtons", "V3ProposalReason"))
                        AssertWithin(part, card, area, part.Name!);

                    vm.Proposals.ToggleAllChangesCommand.Execute(null);
                    HeadlessSettle.Settle(window);
                    NarrowWidthLayout.Capture(window, $"v3-issues-proposal-all-{tag}");
                    var changes = Parts(area, "V3ProposalChangeText").ToList();
                    Assert.Equal(row.Changes.Count, changes.Count);
                    Assert.All(changes, c => Assert.True(c.Bounds.Height >= ((TextBlock)c).FontSize, $"'{((TextBlock)c).Text}' laid out as {c.Bounds}"));
                    foreach (var change in changes) AssertWithinWidth(change, card, area, ((TextBlock)change).Text ?? "");
                    vm.Proposals.ToggleAllChangesCommand.Execute(null);

                    // Apply from the card goes through the proposals' own command; the waiting line and its Apply leave.
                    var apply = Named<Button>(area, "V3ProposalApply");
                    apply.Command!.Execute(apply.CommandParameter);
                    HeadlessSettle.Settle(window);
                    Assert.Equal(ChartProposalStatus.Applied, host.List().Single().Status);
                    Assert.DoesNotContain(area.GetVisualDescendants(), c => c is { Name: "V3ProposalApply", IsEffectivelyVisible: true });

                    // A finding picked from the list takes the card back.
                    var finding = area.GetVisualDescendants().OfType<Button>().First(b => b is { Name: "V3IssueRow", IsEffectivelyVisible: true });
                    finding.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    finding.Command?.Execute(finding.CommandParameter);
                    HeadlessSettle.Settle(window);
                    Assert.DoesNotContain(area.GetVisualDescendants(), c => c is { Name: "V3ProposalDetail", IsEffectivelyVisible: true });
                    Assert.Contains(area.GetVisualDescendants(), c => c is InspectorV3IssueDetailView { IsEffectivelyVisible: true });
                }
                finally
                {
                    restoreLayouts();
                }
            })), CancellationToken.None);

    private static IEnumerable<Control> Parts(Visual root, params string[] names) =>
        root.GetVisualDescendants().OfType<Control>().Where(c => names.Contains(c.Name) && c.IsEffectivelyVisible);

    private static T Named<T>(Visual root, string name) where T : Control
    {
        var found = root.GetVisualDescendants().OfType<T>().Where(c => c.Name == name && c.IsEffectivelyVisible).ToList();
        Assert.True(found.Count == 1, $"{found.Count} visible '{name}' in the v3 Issues area");
        return found[0];
    }

    private static double Top(Visual control, Visual space) => NarrowWidthLayout.TopIn(control, space);

    private static double Bottom(Control control, Visual space) => Top(control, space) + control.Bounds.Height;

    private static void AssertLaidOut(Control control, string what) => ChartProposalsBlockUiPerfSmokeTests.AssertLaidOut(control, what);

    // Inside the frame both ways: no part cut off at the side or by the frame's own height.
    private static void AssertWithin(Control part, Control frame, Visual space, string what)
    {
        AssertWithinWidth(part, frame, space, what);
        var (top, bottom) = (Top(frame, space), Top(frame, space) + (frame is ScrollViewer s ? s.Viewport.Height : frame.Bounds.Height));
        Assert.True(Top(part, space) >= top - 0.5 && Bottom(part, space) <= bottom + 0.5,
            $"{what} spans {Top(part, space)}..{Bottom(part, space)}, cut by {frame.Name} {top}..{bottom}");
    }

    private static void AssertWithinWidth(Control part, Control frame, Visual space, string what)
    {
        var (left, right) = NarrowWidthLayout.Span(part, space);
        var (frameLeft, frameRight) = NarrowWidthLayout.Span(frame, space);
        Assert.True(left >= frameLeft - 0.5 && right <= frameRight + 0.5, $"{what} spans {left}..{right}, cut by {frame.Name} {frameLeft}..{frameRight}");
    }

    /// <summary>One proposal of about forty chart steps (FHP anchors, sections, chord templates, events), each kept only when a dry run with it adds no finding.</summary>
    private static void HoldForty(ChartProposalFixture f, ChartProposalHost host)
    {
        var lead = new ChartArrangementTarget(0, f.Arrangement.Name);
        List<ChartOperationStep> candidates =
        [
            new SetAnchorStep(lead, null, ChartProposalFixture.At(4), 5, null),
            new SetAnchorStep(lead, null, ChartProposalFixture.At(12), 3, null),
            new SetAnchorStep(lead, null, ChartProposalFixture.At(20), 5, null),
            new SetAnchorStep(lead, null, ChartProposalFixture.At(26), 3, null),
            new SetAnchorStep(lead, null, ChartProposalFixture.At(28), 3, null),
            new StampSectionStep(lead, ChartProposalFixture.At(0), "intro", "intro"),
            new StampSectionStep(lead, ChartProposalFixture.At(16), "verse", "verse"),
            new StampSectionStep(lead, ChartProposalFixture.At(24), "chorus", "chorus"),
            new EditChordTemplateStep(lead, ChartProposalFixture.PowerC, "C5 power", null, null, null),
            new EditChordTemplateStep(lead, ChartProposalFixture.OpenEm, "Em", null, null, null),
            .. Enumerable.Range(0, 33).Select(beat => new AddEventStep(lead, ChartProposalFixture.At(beat), ["E3"]))
        ];
        List<ChartOperationStep> kept = [];
        foreach (var step in candidates.Where(_ => kept.Count < 40))
        {
            if (host.Propose(f.Project, Steps([.. kept, step]) with { DryRun = true }).Rejections.Count == 0) kept.Add(step);
        }

        ChartProposalsBlockUiPerfSmokeTests.Held(host.Propose(f.Project, Steps(kept)));

        ChartProposalRequest Steps(IReadOnlyList<ChartOperationStep> steps) =>
            new(ChartProposalFixture.Client, ChartProposalKind.Operations, -1, "", f.Project.GetRevision()) { Operations = steps };
    }
}
