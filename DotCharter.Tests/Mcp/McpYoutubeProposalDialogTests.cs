using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Services.Session;
using DotCharter.Tests.Presentation.Dialogs;
using DotCharter.UI.ViewModels.Shell;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     An accepted MCP audio-from-YouTube proposal (#1295) never skips the rights notice: the app's own
///     <see cref="ProjectMediaCommands" /> opens the normal Audio from YouTube dialog with the URL filled in, and downloads or
///     attaches nothing by itself; the charter answers the notice and starts the download in the dialog.
/// </summary>
public sealed class McpYoutubeProposalDialogTests
{
    private const string Url = "https://www.youtube.com/watch?v=abcdefghijk";

    /// <summary>Runs the caller's init on a recorded screen, then answers as a closed dialog (no download).</summary>
    private sealed class ScreenDialogs : IDialogs
    {
        public RecordingProxy Screen { get; } = (RecordingProxy)(object)RecordingProxy.Create<IYoutubeAudioScreen>().Proxy;

        public int Opens { get; private set; }

        public bool HasOpenDialog => false;

        public event EventHandler<DialogChange>? Changed { add { } remove { } }

        public Task<TResult?> ShowAsync<TContract, TResult>(Action<TContract>? init = null)
            where TContract : class, IDialogScreen<TResult>
        {
            Assert.Equal(typeof(IYoutubeAudioScreen), typeof(TContract));
            Opens++;
            init?.Invoke((TContract)(object)Screen);
            return Task.FromResult(default(TResult));
        }

        public Task<bool> MessageAsync(string title, string message, bool isConfirmation = false) => Task.FromResult(false);

        public bool CloseTop() => false;
    }

    [Fact]
    public async Task Applying_opens_the_youtube_dialog_with_the_url_and_downloads_nothing_itself()
    {
        var state = new ProjectState { ActiveProject = new ChartProject() };
        var dialogs = new ScreenDialogs();
        var (session, calls) = RecordingProxy.Create<IProjectSessionService>();
        var launcher = new YoutubeAudioLauncher(dialogs, state, session, FakeLocalization.English(), new FakeAppLogger());
        var commands = new ProjectMediaCommands(session, state, () => throw new InvalidOperationException("no stems here"),
            youtube: launcher);

        var attached = await commands.AttachYoutubeAudioAsync(Url);

        Assert.False(attached);
        Assert.Equal(1, dialogs.Opens);
        Assert.Equal([$"set_Url({Url})"], dialogs.Screen.Calls);
        Assert.Empty(calls.Calls);
    }
}
