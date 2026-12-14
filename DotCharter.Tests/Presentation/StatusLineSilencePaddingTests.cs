using DotCharter.Presentation;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Maintenance;

namespace DotCharter.Tests.Presentation;

/// <summary>#1667: a held proposal's Add silence says its result on the status bar and hands the same result back.</summary>
public sealed class StatusLineSilencePaddingTests
{
    private sealed class Padding(CommandResult result) : IProjectSilencePadding
    {
        public Task<CommandResult> AddSilenceAsync(double seconds, bool atStart) => Task.FromResult(result);
    }

    [Fact]
    public async Task AFailureIsShownAndReturnedAsTheSameResult()
    {
        var text = FakeLocalization.English();
        var state = new ProjectState();
        var failure = CommandResult.Failed("Status_AddSilenceFailed_NoFfmpeg");

        var returned = await new StatusLineSilencePadding(new Padding(failure), state, text).AddSilenceAsync(2, true);

        Assert.Same(failure, returned);
        Assert.Equal(text["Status_AddSilenceFailed_NoFfmpeg"], state.MainDisplayMessage);
        Assert.Equal(StatusSeverity.Error, state.MainDisplaySeverity);
    }
}
