using DotCharter.Mcp;
using DotCharter.Services.Editing.Proposals;
using ModelContextProtocol.Protocol;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     <c>get_proposal_pictures</c> over a real MCP client, with a spy for the drawing (the real offscreen drawing is
///     <c>ProposalPicturesCardUiPerfSmokeTests</c>): only when asked is anything drawn, the touched measure is drawn from a copy
///     before and a copy after the proposal at the pinned size, the images ride after the text, and a second ask reuses the first.
///     Fixture: 4/4, a beat every 500 ms; a fingering change on the chord at 3.1.
/// </summary>
public sealed class McpProposalPicturesToolTests
{
    private static readonly int[] PowerCBarre = [-1, 1, 3, 3, -1, -1];

    [Fact]
    public async Task Nothing_is_drawn_until_pictures_are_asked_for_and_then_the_touched_measure_is_drawn_before_and_after()
    {
        var images = new McpRenderMeasuresToolTests.SpyImages();
        await using var rig = await McpTestRig.StartAsync(images: images);
        var id = Hold(rig);
        await rig.ReadAsync("list_proposals");
        Assert.Empty(images.Timelines);

        var result = await rig.Client.CallToolAsync("get_proposal_pictures", new Dictionary<string, object?> { ["id"] = id },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(2, images.Timelines.Count);
        var (before, after) = (images.Timelines[0], images.Timelines[1]);
        Assert.Equal((4000.0, 6000.0, ProposalPictures.PixelsPerMeasure, ProposalPictures.Height), (before.From, before.To, before.Width, before.Height));
        Assert.Equal((before.From, before.To, before.Width, before.Height), (after.From, after.To, after.Width, after.Height));
        // The live chart is never drawn: both pictures come from copies, and the two copies differ at the chord.
        Assert.NotSame(rig.Fixture.Arrangement, before.Arrangement);
        Assert.NotSame(before.Arrangement, after.Arrangement);
        Assert.NotSame(rig.Fixture.Project, images.Projects[0]);
        Assert.Equal(rig.Fixture.ChordAt(8).TemplateId, images.Projects[0]!.Arrangements[0].Levels[0].Chords.First(c => c.Position.BeatId == 8).TemplateId);
        Assert.NotEqual(images.Projects[0]!.Arrangements[0].Levels[0].Chords.First(c => c.Position.BeatId == 8).TemplateId,
            images.Projects[1]!.Arrangements[0].Levels[0].Chords.First(c => c.Position.BeatId == 8).TemplateId);
        var text = string.Concat(result.Content.OfType<TextContentBlock>().Select(b => b.Text));
        using var json = System.Text.Json.JsonDocument.Parse(text);
        var picture = Assert.Single(json.RootElement.GetProperty("pictures").EnumerateArray());
        Assert.Equal((3, 3, 0), (picture.GetProperty("fromMeasure").GetInt32(), picture.GetProperty("toMeasure").GetInt32(), picture.GetProperty("level").GetInt32()));
        Assert.Equal(2, result.Content.OfType<ImageContentBlock>().Count());
    }

    [Fact]
    public async Task Asking_again_for_the_same_proposal_draws_nothing_new_and_image_false_sends_sizes_only()
    {
        var images = new McpRenderMeasuresToolTests.SpyImages();
        await using var rig = await McpTestRig.StartAsync(images: images);
        var id = Hold(rig);

        await rig.ReadAsync("get_proposal_pictures", new { id });
        var again = await rig.Client.CallToolAsync("get_proposal_pictures", new Dictionary<string, object?> { ["id"] = id, ["image"] = false },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(2, images.Timelines.Count);
        Assert.Empty(again.Content.OfType<ImageContentBlock>());
    }

    [Fact]
    public async Task A_proposal_that_is_not_held_or_not_yours_is_a_tool_error()
    {
        var images = new McpRenderMeasuresToolTests.SpyImages();
        await using var rig = await McpTestRig.StartAsync(images: images);
        var id = Hold(rig);

        var (unknown, unknownError) = await rig.CallAsync("get_proposal_pictures", new { id = "p99-none" });
        Assert.Equal(ChartProposalApplyResult.Applied, rig.Fixture.Host.Apply(id, rig.Fixture.Project, rig.Fixture.History));
        var (applied, appliedError) = await rig.CallAsync("get_proposal_pictures", new { id });

        Assert.True(unknownError);
        Assert.Contains("none of your proposals", unknown, StringComparison.Ordinal);
        Assert.True(appliedError);
        Assert.Contains("held chart proposal", applied, StringComparison.Ordinal);
        Assert.Empty(images.Timelines);
    }

    [Fact]
    public async Task A_picture_that_cannot_be_drawn_is_a_tool_error_with_the_reason()
    {
        await using var rig = await McpTestRig.StartAsync(images: new McpRenderMeasuresToolTests.SpyImages { Fail = "no Vulkan device" });
        var id = Hold(rig);

        var (text, isError) = await rig.CallAsync("get_proposal_pictures", new { id });

        Assert.True(isError);
        Assert.Contains("no Vulkan device", text, StringComparison.Ordinal);
    }

    private static string Hold(McpTestRig rig)
    {
        var f = rig.Fixture;
        var verdict = f.Host.Propose(f.Project, f.Request(ChartProposalKind.Fingering) with { Chords = [f.Chord(8, PowerCBarre)] });
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(r => r.Reason)));
        return verdict.Proposal!.Id;
    }
}
