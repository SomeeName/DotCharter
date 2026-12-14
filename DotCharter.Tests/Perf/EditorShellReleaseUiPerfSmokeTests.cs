using System.Globalization;
using Avalonia.Controls;
using DotCharter.UI.Views;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The editor-shell classes looked like they kept 340-600 MB each after they ended
///     (#1721, from the per-class report of #1697). They did not: the probe measured
///     inside the release, while Avalonia's last-app statics still reached the app
///     being released. These pin both halves: the shell of a real editor-shell case is
///     collected once the next dispatch has started, and the probe's line for that
///     case holds what it left behind, not the whole shell.
/// </summary>
[Collection("HeadlessUI")]
public sealed class EditorShellReleaseUiPerfSmokeTests
{
    // One freshly booted app is in every line; a case that leaves its shell behind adds 340+ MB.
    private const double MaxRetainedMb = 50;

    [Fact]
    public async Task AnEditorShellCase_LeavesNoShell_AndTheProbeSaysSo()
    {
        var ct = TestContext.Current.CancellationToken;
        var windows = new List<WeakReference>();
        var restore = HeadlessMemoryProbe.LogPath;
        var log = Path.Combine(Path.GetTempPath(), $"dotcharter-memprobe-{Guid.NewGuid():N}.tsv");
        HeadlessMemoryProbe.LogPath = log;
        try
        {
            await HeadlessSessionFixture.Dispatch(() =>
                Window.WindowOpenedEvent.AddClassHandler<MainWindow>((w, _) => windows.Add(new WeakReference(w))), ct);
            // Lines written so far belong to cases before this one.
            File.Delete(log);

            // A case that builds the whole editor window (one of the classes the report flagged).
            await new InspectorProjectTabsUiPerfSmokeTests().TheRiffLibrary_HoldsLongNamesAndASelection_InEveryCard();

            var alive = await HeadlessSessionFixture.Dispatch(() =>
            {
                for (var i = 0; i < 3; i++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }

                return windows.Count(w => w.IsAlive);
            }, ct);

            Assert.NotEmpty(windows); // otherwise the case built no editor window and this proves nothing
            Assert.Equal(0, alive);

            var heaps = File.ReadAllLines(log)
                .Select(l => double.Parse(l.Split('\t')[3], CultureInfo.InvariantCulture))
                .ToArray();
            // The empty dispatch above and the editor-shell case, each measured when the next dispatch began.
            Assert.Equal(2, heaps.Length);
            var spread = heaps.Max() - heaps.Min();
            Assert.True(spread < MaxRetainedMb,
                $"the probe's lines differ by {spread:0} MB ({string.Join(" / ", heaps.Select(h => h.ToString("0", CultureInfo.InvariantCulture)))} MB) " +
                "although the editor window was collected: it measured while the released app was still reachable.");
        }
        finally
        {
            HeadlessMemoryProbe.LogPath = restore;
            File.Delete(log);
        }
    }
}
