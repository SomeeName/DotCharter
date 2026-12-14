using DotCharter.Services.Infrastructure.CrashReporting;
using DotCharter.UI;

namespace DotCharter.Tests.UI;

/// <summary>The crash paths <see cref="AppCrashHandlers" /> logs, and the exit marker.</summary>
public sealed class AppCrashHandlersTests
{
    private readonly FakeAppLogger _logger = new();

    private AppCrashHandlers Handlers() =>
        new(_logger, new CrashReportService(() => new AppConfig { CrashReportOptIn = false }, _logger), () => null);

    [Fact]
    public void AnUnhandledException_IsLoggedAsUnhandled()
    {
        var boom = new InvalidOperationException("boom");

        Handlers().OnUnhandled(boom);

        var entry = Assert.Single(_logger.Snapshot(), e => e.Message == "[unhandled:AppDomain]");
        Assert.Same(boom, entry.Exception);
    }

    [Fact]
    public void ANonExceptionThrowable_IsWrappedWithItsText()
    {
        Handlers().OnUnhandled("not an exception");

        var entry = Assert.Single(_logger.Snapshot(), e => e.Message == "[unhandled:AppDomain]");
        Assert.Equal("not an exception", entry.Exception?.Message);
    }

    [Fact]
    public void AnUnobservedTaskException_IsLogged_AndMarkedObserved()
    {
        var args = new UnobservedTaskExceptionEventArgs(new AggregateException(new InvalidOperationException("lost")));

        Handlers().OnUnobserved(args);

        Assert.True(args.Observed);
        Assert.Single(_logger.Snapshot(), e => e.Message == "[unhandled:TaskScheduler]");
    }

    [Fact]
    public void ProcessExit_WritesTheSessionTallyFirst_ThenTheExitMarker()
    {
        Handlers().OnProcessExit();

        var lines = _logger.Snapshot().Select(e => e.Message).ToArray();
        Assert.Equal("ChartingSession: unavailable.", lines[0]);
        Assert.StartsWith("Process exit handler invoked.", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void Install_RecordsAnUndoForEachOfTheThreeProcessWideHooks()
    {
        var unhooks = new List<Action>();

        Handlers().Install(unhooks);
        foreach (var unhook in unhooks) unhook();

        Assert.Equal(3, unhooks.Count);
    }
}
