using DotCharter.Localization;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.State;

namespace DotCharter.Presentation;

/// <summary>Add silence for a held proposal: its result goes to the status bar in the app's words and is handed back.</summary>
public sealed class StatusLineSilencePadding(IProjectSilencePadding inner, ProjectState state, ILocalizationService loc)
    : IProjectSilencePadding
{
    public async Task<CommandResult> AddSilenceAsync(double seconds, bool atStart)
    {
        var result = await inner.AddSilenceAsync(seconds, atStart);
        state.Show(result, loc);
        return result;
    }
}
