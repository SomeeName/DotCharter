using Avalonia.Controls;
using DotCharter.UI.Controls.InspectorV3;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The v3 Flow panel behind layout A on both docks: the sections take one, two or three columns by width (never more
///     than <see cref="InspectorV3FlowPanel.MaxColumns" />), the lead spans the columns on top, and a panel too short for
///     everything closes its empty sections from the end, except one the user opened.
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorV3FlowPanelUiPerfSmokeTests
{
    private static InspectorV3Section Section(string title, double height, bool empty = false) =>
        new() { Title = title, IsEmpty = empty, Body = new Border { Height = height } };

    private static InspectorV3FlowPanel Panel(double viewport, int maxColumns = 3) => new()
    {
        ViewportHeight = viewport,
        MaxColumns = maxColumns,
        Children = { Section("Shape", 120), Section("Technique", 90), Section("Bends", 60, empty: true), Section("Findings", 70, empty: true) }
    };

    private static void Laid(InspectorV3FlowPanel panel, int width, Action check)
    {
        var window = new Window { Width = width, Height = 900, Content = panel };
        window.Show();
        try
        {
            window.UpdateLayout();
            check();
        }
        finally
        {
            window.Close();
        }
    }

    [Theory]
    [InlineData(380, 3, 1)]
    [InlineData(600, 3, 2)]
    [InlineData(1040, 1, 1)]
    public async Task TheSections_TakeTheColumnsTheWidthAllows_UpToMaxColumns(int width, int maxColumns, int columns) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var panel = Panel(2000, maxColumns);
            Laid(panel, width, () =>
            {
                Assert.Equal(columns, panel.Columns);
                var lead = panel.Children[0];
                Assert.True(lead.Bounds.Width >= width - 1, $"the lead spans {lead.Bounds.Width} of {width}");
                Assert.All(panel.Children.Skip(1), c => Assert.True(c.Bounds.Top >= lead.Bounds.Bottom, $"{c.Bounds} overlaps the lead"));
            });
        }, CancellationToken.None);

    [Fact]
    public async Task AWidePanel_UsesTwoOrThreeColumns() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var panel = Panel(2000);
            Laid(panel, 1040, () => Assert.InRange(panel.Columns, 2, 3));
        }, CancellationToken.None);

    [Fact]
    public async Task AShortPanel_ClosesEmptySectionsFromTheEnd_ButNotOneTheUserOpened() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var panel = Panel(260, maxColumns: 1);
            var findings = (InspectorV3Section)panel.Children[3];
            Laid(panel, 400, () =>
            {
                Assert.True(findings.IsAutoClosed, "the last empty section stayed open on a short panel");
                Assert.False(((InspectorV3Section)panel.Children[1]).IsAutoClosed, "a section with content was closed");
            });
            var opened = Panel(260, maxColumns: 1);
            ((InspectorV3Section)opened.Children[3]).ManualOpen = true;
            Laid(opened, 400, () => Assert.False(((InspectorV3Section)opened.Children[3]).IsAutoClosed, "the section the user opened was closed"));
            var tall = Panel(2000, maxColumns: 1);
            Laid(tall, 400, () => Assert.DoesNotContain(tall.Children.OfType<InspectorV3Section>(), s => s.IsAutoClosed));
        }, CancellationToken.None);
}
