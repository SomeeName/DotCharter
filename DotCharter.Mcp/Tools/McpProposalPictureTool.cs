using DotCharter.Services.Editing.Proposals;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>get_proposal_pictures: one of the client's held proposals and whether to send the images inline.</summary>
internal sealed record ProposalPicturesArgs(string Id, bool Image = true);

/// <summary>
///     <c>get_proposal_pictures</c>: the touched measures of one of the client's held chart proposals, drawn as the 2D timeline
///     shows them now and as they would look after the proposal (<see cref="ProposalPictures" />), at most a few stretches of
///     a few measures. The images ride beside the answer text, before then after for each stretch, in the order the text lists.
///     Changes no chart data; nothing is drawn until this is called.
/// </summary>
internal sealed class McpProposalPictureTool(ChartProposalHost host, IUiDispatcher ui, IMcpOpenChart chart, ProposalPictures pictures)
{
    /// <summary>The most PNG bytes sent inline; a larger set is described by size only.</summary>
    public const int MaxInlineBytes = McpRenderTool.MaxInlineBytes;

    public async Task<object> PicturesAsync(string source, ProposalPicturesArgs a)
    {
        McpChartScope.RequireProject(chart);
        if (!pictures.Available) throw new McpToolException("chart pictures are not available in this build");
        await pictures.PrepareAsync();
        var set = await ui.InvokeAsync(() =>
        {
            var project = McpChartScope.RequireProject(chart);
            var proposal = host.List(source).FirstOrDefault(p => p.Id == a.Id)
                           ?? throw new McpToolException($"none of your proposals has the id \"{a.Id}\"; call list_proposals");
            if (proposal.Status != ChartProposalStatus.Held || proposal.Tone is not null || proposal.Kind.IsProjectTone())
                throw new McpToolException("only a held chart proposal has pictures (not a tone proposal, and not one that was applied, rejected or went stale)");
            try
            {
                return pictures.Of(project, a.Id);
            }
            catch (InvalidOperationException e)
            {
                throw new McpToolException($"the picture cannot be drawn: {e.Message}");
            }
        });
        if (set is null)
            return new { id = a.Id, pictures = Array.Empty<object>(), note = "the proposal changes no measure the timeline draws, or it cannot run on the chart as it is now" };
        var all = set.Pictures.SelectMany(p => new[] { p.Before.Bytes, p.After.Bytes }).ToList();
        var inline = a.Image && all.Sum(b => (long)b.Length) <= MaxInlineBytes;
        var body = new
        {
            id = a.Id,
            touchedMeasures = set.TouchedMeasures,
            pictures = set.Pictures.Select(p => new
            {
                arrangement = p.Region.ArrangementIndex,
                arrangementName = p.Region.ArrangementName,
                level = p.Region.LevelIndex,
                fromMeasure = p.Region.FirstMeasure,
                toMeasure = p.Region.LastMeasure,
                truncated = p.Region.Truncated,
                width = p.Before.Width,
                height = p.Before.Height,
                beforeBytes = p.Before.Bytes.Length,
                afterBytes = p.After.Bytes.Length
            }).ToList(),
            inline,
            note = inline
                ? "Images follow in order: before, then after, for each picture listed."
                : a.Image ? $"The images are larger than {MaxInlineBytes / 1024} KB together, so none are sent." : "No images were asked for."
        };
        return inline ? new McpImageAnswer(body, all) : body;
    }
}
