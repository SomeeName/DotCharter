using DotCharter.Services.Audio.StemSeparation;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Shell;

namespace DotCharter.Tests.UI.ViewModels.Shell;

/// <summary>
///     Separate stems from the menu or the mixer button has no screen of its own. When the
///     run is refused (here: the song audio cannot be found), the reason must reach the
///     status line; it used to only reached the log and the button looked dead.
/// </summary>
public sealed class StemRefusalVisibleTests
{
    [Fact]
    public async Task ARunThatFindsNoAudio_SaysSoOnTheStatusLine()
    {
        // A folder segment ending in a dot is one the audio lookup refuses.
        var projectPath = Path.Combine(Path.GetTempPath(), "dc-stem-refusal", "Say It.", "project.dcproj");
        var state = new ProjectState
        {
            ActiveProject = new ChartProject(),
            CurrentProjectPath = projectPath,
            CurrentAudioFileName = "song.ogg"
        };
        var ui = new GatedInlineDispatcher();
        using var mixer = new StemMixerViewModel(new ProjectState(), new FakeAudioPlaybackService(),
            FakeLocalization.KeysOnly(), ui: ui);
        var vm = new StemSeparationViewModel(state, null!, mixer, null!, ui, new FakeAppLogger(),
            FakeLocalization.KeysOnly(), new NeverCalledSeparator());

        await vm.SeparateStemsCommand.ExecuteAsync(null);

        Assert.Contains("StemSeparation_NoSongAudio", state.MainDisplayMessage, StringComparison.Ordinal);
        Assert.Equal(StatusSeverity.Warning, state.MainDisplaySeverity);
    }

    [Theory]
    [InlineData(SongStemSeparationStatus.Failed, StatusSeverity.Error)]
    [InlineData(SongStemSeparationStatus.Unavailable, StatusSeverity.Warning)]
    [InlineData(SongStemSeparationStatus.AlreadyRunning, StatusSeverity.Info)]
    public void EveryRefusalWithAReason_IsShown(SongStemSeparationStatus status, StatusSeverity severity)
    {
        var state = new ProjectState();
        var vm = new StemSeparationViewModel(state, null!, null!, null!, new GatedInlineDispatcher(),
            new FakeAppLogger(), FakeLocalization.KeysOnly());

        vm.ReportRefusal(new SongStemSeparationOutcome(status, "why"));

        Assert.Equal("why", state.MainDisplayMessage);
        Assert.Equal(severity, state.MainDisplaySeverity);
    }

    [Theory]
    [InlineData(SongStemSeparationStatus.Separated)]
    [InlineData(SongStemSeparationStatus.Cancelled)]
    [InlineData(SongStemSeparationStatus.Declined)]
    public void AnOutcomeTheUserAlreadySaw_LeavesTheStatusLineAlone(SongStemSeparationStatus status)
    {
        var state = new ProjectState();
        state.SetMessage("before");
        var vm = new StemSeparationViewModel(state, null!, null!, null!, new GatedInlineDispatcher(),
            new FakeAppLogger(), FakeLocalization.KeysOnly());

        vm.ReportRefusal(new SongStemSeparationOutcome(status, "why"));

        Assert.Equal("before", state.MainDisplayMessage);
    }

    private sealed class NeverCalledSeparator : IStemSeparationService
    {
        public Task<bool> IsAvailableAsync(CancellationToken ct = default) => Task.FromResult(true);
        public Task<string> DescribeBackendAsync(CancellationToken ct = default) => Task.FromResult("unused");

        public Task<StemSeparationResult> SeparateAsync(string inputAudioPath, string outputDirectory,
            IProgress<double>? progress = null, CancellationToken ct = default) =>
            throw new InvalidOperationException("The audio was not found, so nothing may separate.");
    }
}
