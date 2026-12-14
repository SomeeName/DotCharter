using DotCharter.UI;
using DotCharter.UI.ViewModels.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The shell's edit verbs (<c>EditorCommands</c>, #1765) run against the app's OWN shell: Zoom in and Zoom out
///     move the timeline scale in opposite directions, and Follow playhead flips the one flag the timeline reads.
/// </summary>
[Collection("HeadlessUI")]
public sealed class ShellEditCommandsUiPerfSmokeTests
{
    [Fact]
    public Task ZoomAndFollow_ActOnTheEditorsState() => HeadlessSessionFixture.Dispatch(ZoomAndFollow, TestContext.Current.CancellationToken);

    private static void ZoomAndFollow()
    {
        var shell = (App.Services ?? throw new InvalidOperationException("the headless app session did not boot"))
            .GetRequiredService<MainWindowViewModel>();
        var state = shell.ProjectState;
        var previous = (state.PixelsPerMs, state.TimelineFollowsPlayhead);
        try
        {
            var start = state.PixelsPerMs;
            shell.EditCommands.ZoomInCommand.Execute(null);
            Assert.True(state.PixelsPerMs > start, $"Zoom in left the scale at {state.PixelsPerMs} (from {start})");

            var zoomedIn = state.PixelsPerMs;
            shell.EditCommands.ZoomOutCommand.Execute(null);
            Assert.True(state.PixelsPerMs < zoomedIn, $"Zoom out left the scale at {state.PixelsPerMs} (from {zoomedIn})");

            var follows = state.TimelineFollowsPlayhead;
            shell.EditCommands.ToggleTimelineFollowCommand.Execute(null);
            Assert.NotEqual(follows, state.TimelineFollowsPlayhead);
        }
        finally
        {
            (state.PixelsPerMs, state.TimelineFollowsPlayhead) = previous;
        }
    }
}
