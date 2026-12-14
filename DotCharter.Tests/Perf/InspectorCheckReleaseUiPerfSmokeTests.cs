using Avalonia.Threading;
using DotCharter.UI;
using DotCharter.UI.ViewModels.Shell;
using DotCharter.UI.Views;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     A background check still running when a case ends must not keep that
///     case's app alive into the next one (#1785). The inspector's issue pass and
///     the export-readiness project check run on worker threads, and both hold
///     their view model, and through it the whole app, until they land. The
///     headless memory probe takes its reading at the start of the next dispatch,
///     so a check that outlived the case made the probe count the whole released
///     app (about 250 MB with a dense chart) as kept by that class. Each case here
///     holds one check open well past the end of its body, then asserts from the
///     next dispatch that the released app can be collected.
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorCheckReleaseUiPerfSmokeTests
{
    /// <summary>How long the held check keeps working after it was started; far longer than a dispatch's teardown.</summary>
    private static readonly TimeSpan Hold = TimeSpan.FromSeconds(2);

    [Fact]
    public Task AnIssuePassStillRunningWhenTheCaseEndsDoesNotKeepTheAppAlive() =>
        AssertAppIsCollectable(shell =>
        {
            var issues = shell.Inspector.Issues;
            issues.OffThread = work => Task.Run(() =>
            {
                Thread.Sleep(Hold);
                return work();
            });
            issues.RefreshIssues();
            Assert.False(issues.Pending.IsCompleted, "the held issue pass should still be running when the case ends");
        });

    [Fact]
    public Task AProjectCheckStillRunningWhenTheCaseEndsDoesNotKeepTheAppAlive() =>
        AssertAppIsCollectable(shell =>
        {
            var report = shell.Inspector.ExportReadiness;
            report.ProjectReportOffThread = work => Task.Run(() =>
            {
                Thread.Sleep(Hold);
                return work();
            });
            report.RefreshChartReport();
            Dispatcher.UIThread.RunJobs();
            Assert.False(report.ProjectReportPending.IsCompleted, "the held project check should still be running when the case ends");
        });

    private static async Task AssertAppIsCollectable(Action<MainWindowViewModel> startHeldCheck)
    {
        var ct = TestContext.Current.CancellationToken;
        WeakReference? app = null;
        await HeadlessSessionFixture.Dispatch(() =>
        {
            app = new WeakReference(Avalonia.Application.Current);
            var services = App.Services ?? throw new InvalidOperationException("headless services are unavailable");
            var shell = services.GetRequiredService<MainWindowViewModel>();
            var window = new MainWindow { DataContext = shell };
            window.Show();
            shell.ChartEditor.ApplyProject(SmallProject(), resetHistory: true);
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.ApplicationIdle);
            Assert.True(window.Bounds.Width > 0);
            HeadlessIssuePass.Await(shell.Inspector.Issues);
            startHeldCheck(shell);
        }, ct);

        // The next dispatch boots its own app, so Avalonia's last-app statics no
        // longer reach the released one: what is alive now is what the case left.
        await HeadlessSessionFixture.Dispatch(() =>
        {
            for (var i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            Assert.False(app!.IsAlive, "the released app is still reachable through a check that outlived its case");
        }, ct);
    }

    private static ChartProject SmallProject()
    {
        var project = new ChartProject();
        for (var i = 0; i < 16; i++) project.Beats.Add(new BeatMarker { Time = i * 500.0, Bpm = 120, IsMeasure = i % 4 == 0 });
        foreach (var (name, type) in new[] { ("Lead", ArrangementType.Lead), ("Bass", ArrangementType.Bass) })
        {
            var arrangement = new Arrangement { Name = name, ArrangementType = type };
            arrangement.Levels.Add(new ChartLevel());
            project.Arrangements.Add(arrangement);
        }

        return project;
    }
}
