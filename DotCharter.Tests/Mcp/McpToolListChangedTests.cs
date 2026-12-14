using System.Text.Json;
using DotCharter.Mcp;
using ModelContextProtocol.Protocol;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     The server tells a connected client when the tool list it serves changes (#1413): it declares
///     <c>tools.listChanged</c>, sends <c>notifications/tools/list_changed</c> when an add-on's tools come
///     or go, and a call the served list does not know, or one with an older argument shape, is refused
///     with the hint to reload the tool list.
/// </summary>
public sealed class McpToolListChangedTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task Add_on_tools_coming_and_going_are_announced_and_served()
    {
        await using var rig = await McpTestRig.StartAsync();
        Assert.True(rig.Client.ServerCapabilities.Tools?.ListChanged);
        var announced = 0;
        var next = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var handler = rig.Client.RegisterNotificationHandler(NotificationMethods.ToolListChangedNotification, (_, _) =>
        {
            Interlocked.Increment(ref announced);
            next.TrySetResult();
            return ValueTask.CompletedTask;
        });
        var before = await rig.Client.ListToolsAsync(cancellationToken: Token);

        rig.Server.SetAddOnTools("echo-add-on", [EchoTool()]);
        await next.Task.WaitAsync(Bound, Token);
        var after = await rig.Client.ListToolsAsync(cancellationToken: Token);
        Assert.Equal([.. before.Select(t => t.Name), "addon_echo"], after.Select(t => t.Name));
        var echo = await rig.ReadAsync("addon_echo", new { word = "riff" });
        Assert.Equal("riff", echo.GetProperty("word").GetString());

        next = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Server.RemoveAddOnTools("echo-add-on");
        await next.Task.WaitAsync(Bound, Token);
        Assert.Equal(2, Volatile.Read(ref announced));
        var (text, isError) = await rig.CallAsync("addon_echo", new { word = "riff" });
        Assert.True(isError);
        Assert.Contains(McpJson.ReloadHint, text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_add_on_tool_cannot_take_a_name_the_app_serves()
    {
        var server = McpTestServer();
        Assert.Throws<ArgumentException>(() => server.SetAddOnTools("x", [EchoTool() with { Name = "get_project" }]));
        Assert.DoesNotContain("addon_echo", server.ToolNames);
    }

    [Theory]
    [InlineData("get_project", """{"scope":"old"}""")]
    [InlineData("propose_steps", """{"revision":"r1","steps":[{"op":"stepFromAnOlderApp"}]}""")]
    [InlineData("describe_op", """{"name":"stepFromAnOlderApp"}""")]
    [InlineData("tool_from_an_older_app", "{}")]
    public async Task A_call_from_an_older_tool_list_is_told_to_reload_it(string tool, string arguments)
    {
        await using var rig = await McpTestRig.StartAsync();
        var args = JsonSerializer.Deserialize<Dictionary<string, object?>>(arguments)!;
        var (text, isError) = await rig.CallAsync(tool, args);
        Assert.True(isError, text);
        Assert.Contains(McpJson.ReloadHint, text, StringComparison.Ordinal);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DotCharterMcpServer McpTestServer()
    {
        var fixture = new DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture();
        return new DotCharterMcpServer(new TestUiDispatcher(), new FakeOpenChart { Project = fixture.Project }, fixture.Host,
            new DotCharter.Services.Editing.Quality.ChartQualityReporter(new ArrangementValidationService(new FakeAppLogger())));
    }

    private static McpAddOnTool EchoTool() => new("addon_echo", "Answers the word it is given.",
        JsonDocument.Parse("""{"type":"object","properties":{"word":{"type":"string"}},"required":["word"],"additionalProperties":false}""").RootElement.Clone(),
        true, args => Task.FromResult(JsonDocument.Parse($$"""{"word":{{args.GetProperty("word").GetRawText()}}}""").RootElement.Clone()));
}
