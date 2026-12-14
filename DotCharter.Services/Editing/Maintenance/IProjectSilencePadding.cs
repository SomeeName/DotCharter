namespace DotCharter.Services.Editing.Maintenance;

/// <summary>
///     Tempo map ▸ Add silence as a call that says whether it worked: the same padding of the song and its stems, the
///     same progress and status lines and the same undo step as the menu. A held chart proposal that adds silence runs
///     it on Apply (<see cref="Proposals.ChartProposalHost.ApplyAsync" />). <see cref="TempoMapMaintenance" />
///     implements it.
/// </summary>
public interface IProjectSilencePadding
{
    /// <summary>
    ///     Pads <paramref name="seconds" /> of silence at the start or the end of the open song. The result says whether
    ///     it was added (<see cref="CommandResult.Succeeded" />) and, when it was not, why.
    /// </summary>
    Task<CommandResult> AddSilenceAsync(double seconds, bool atStart);
}
