using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Selection;
using DotCharter.Services.Export;
using DotCharter.Services.Editing.Tracks;
using DotCharter.Presentation.Dialogs;
using DotCharter.Services.Infrastructure.Documents;
using DotCharter.Services.Infrastructure.Recovery;
using DotCharter.Services.Session;
using DotCharter.Tests.Presentation.Dialogs;
using DotCharter.Tone.Diagnostics;
using DotCharter.Tone.Infrastructure.Storage;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Shell;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.UI.ViewModels.Shell;

/// <summary>
///     Issue #1076: the File menu is built (as part of the shell) before the session
///     loads the app config, so its first read of the recent list sees the empty
///     default. The list used to fill in only when the startup reload of the last
///     project recorded that project again. When the last project had been moved or
///     renamed, that reload never happened and Open Recent stayed greyed out for the
///     whole run, even though every other entry was still on disk.
/// </summary>
public sealed class ProjectMenuRecentAfterLoadTests
{
    [Fact]
    public async Task AMenuBuiltBeforeTheConfigLoads_ShowsTheRecentProjectsOnceItLoads()
    {
        using var h = new Harness();
        // The owner's case: the newest entry (and the last project) was renamed away.
        var gone = Path.Combine(h.Dir, "renamed folder", "newest.dcproj");
        h.Config.AppConfig.LastProjectPath = gone;
        h.Config.AppConfig.RecentProjects.Add(Entry(gone, "Newest"));
        var live = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            var path = Path.Combine(h.Dir, $"song{i}.dcproj");
            File.WriteAllText(path, "{}");
            live.Add(path);
            h.Config.AppConfig.RecentProjects.Add(Entry(path, $"Song {i}"));
        }

        using var menu = h.BuildMenu();
        h.Ui.Drain();
        Assert.Empty(menu.RecentProjects);

        h.Session.LoadAppConfig();
        h.Ui.Drain();

        // The unverified rows publish at once ...
        Assert.Equal([gone, .. live], menu.RecentProjects.Select(r => r.Path));
        Assert.True(menu.HasRecentProjects);

        // ... and the prune on a worker then drops the renamed one and keeps the rest.
        for (var waited = 0; waited < 600 && menu.RecentProjects.Count != live.Count; waited++)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
            h.Ui.Drain();
        }

        Assert.Equal(live, menu.RecentProjects.Select(r => r.Path));
    }

    private static RecentProjectEntry Entry(string path, string name) =>
        new() { Path = path, DisplayName = name, LastOpenedUtc = DateTime.UtcNow };

    private sealed class Harness : IDisposable
    {
        public Harness()
        {
            Dir = Directory.CreateTempSubdirectory("dotcharter-recent-").FullName;
            var logger = new FakeAppLogger();
            var transport = new TransportViewModel(Audio, State, Config, FakeLocalization.KeysOnly());
            var selection = new SelectionService();
            var history = new HistoryService(logger);
            var editor = new ChartEditorViewModel(
                State, transport, history, selection,
                new TempoService(logger), new TrackContextRegistry(State, selection), FakeLocalization.KeysOnly(), FixedChordNamingPolicy.Default);
            Session = new ProjectSessionService(
                Audio, Config, logger, new FakeFileStorageService(),
                RecordingProxy.Create<IProjectDocumentService>().Proxy, State, transport, editor, new TempoService(logger),
                RecordingProxy.Create<ICrashRecoveryService>().Proxy, history,
                RecordingProxy.Create<ISaveCompanionService>().Proxy,
                uiDispatcher: new TestUiDispatcher(),
                localization: FakeLocalization.English(),
                pathRekey: new FakeProjectPathRekey());
        }

        public string Dir { get; }
        public ProjectState State { get; } = new();
        public FakeConfigurationService Config { get; } = new();
        public FakeAudioPlaybackService Audio { get; } = new();
        public ProjectSessionService Session { get; }
        public QueuedUiDispatcher Ui { get; } = new();

        public ProjectMenuViewModel BuildMenu()
        {
            var logger = new FakeAppLogger();
            var (maintenance, _) = RecordingProxy.Create<ITestMaintenance>();
            return new ProjectMenuViewModel(Session, State,
                new ImportMenuViewModel(logger, ImportMenuViewModelTests.Offer(State, logger), ImportMenuViewModelTests.CleanupOffer()),
                maintenance, RecordingProxy.Create<IDialogs>().Proxy, Ui, logger,
                FakeLocalization.English(), DotCharter.Services.Plugins.PackageFeatures.All, new FakeFileStorageService(),
                exportFiles: new ExportTargetWriter());
        }

        public void Dispose()
        {
            Session.Dispose();
            BestEffortDelete.Directory(Dir);
        }
    }

    /// <summary>Holds posted work until the test drains it, so the menu's collection is
    /// only ever touched from the test's own thread.</summary>
    private sealed class QueuedUiDispatcher : IUiDispatcher
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _queue = new();

        public bool CheckAccess() => true;
        public void Post(Action action) => _queue.Enqueue(action);
        public void PostNormal(Action action) => _queue.Enqueue(action);

        public Task InvokeAsync(Action action)
        {
            action();
            return Task.CompletedTask;
        }

        public Task<T> InvokeAsync<T>(Func<T> func) => Task.FromResult(func());
        public Task<T> InvokeAsync<T>(Func<Task<T>> func) => func();
        public IDisposable SchedulePeriodic(TimeSpan period, Action tick) => new MemoryStream();

        public void Drain()
        {
            while (_queue.TryDequeue(out var action)) action();
        }
    }
}
