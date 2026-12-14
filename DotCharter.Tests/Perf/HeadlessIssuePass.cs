using System.Diagnostics;
using Avalonia.Threading;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The inspector's issue pass runs on a worker and lands through a dispatcher post, so a
///     headless test that reads the list right after <c>RefreshIssues</c> races it. This pumps the
///     headless dispatcher until the pass has landed (bounded: a hang fails, it never stalls the run).
/// </summary>
internal static class HeadlessIssuePass
{
    private static readonly TimeSpan Detector = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     The one way a test brings the Issues tab to a settled list (#1798). Seeding or switching the project queues
    ///     the inspector's 150 ms debounced refresh; left to fire later it lands a second pass with NEW issue objects
    ///     while a finding is picked, and the pick falls back to the first line. Run the queued pass now, then the
    ///     explicit one, then wait for it.
    /// </summary>
    public static void Refresh(InspectorViewModel vm)
    {
        vm.FlushIssueRefresh();
        vm.Issues.RefreshIssues();
        Await(vm.Issues);
    }

    public static void Await(InspectorIssuesViewModel issues)
    {
        var settled = issues.SettleAsync();
        var clock = Stopwatch.StartNew();
        while (!settled.IsCompleted)
        {
            if (clock.Elapsed > Detector) throw new TimeoutException("the inspector issue pass never landed");
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(1);
        }

        settled.GetAwaiter().GetResult();
        Dispatcher.UIThread.RunJobs();
    }
}
