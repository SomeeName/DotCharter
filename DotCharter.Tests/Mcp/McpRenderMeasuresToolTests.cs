using DotCharter.Mcp;
using DotCharter.Mcp.Tools;
using DotCharter.Tests.Services.Editing.Proposals;
using ModelContextProtocol.Protocol;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     <c>render_measures</c> (#1390) over a real MCP client, with a spy for the pictures (the real offscreen drawing is
///     <c>McpChartImagesUiPerfSmokeTests</c>): the measure range becomes the drawn time span and picture size, a hand
///     shape's grip reaches the fingering board, the PNGs land in <c>export/renders</c> with their sizes, <c>image: true</c>
///     also sends them as image content, and bad ranges or hand shapes are refused. Fixture: 4/4, a beat every 500 ms,
///     a C5 hand shape at 3.1.
/// </summary>
public sealed class McpRenderMeasuresToolTests : IDisposable
{
    private readonly string _projectFolder = Path.Combine(Path.GetTempPath(), "dc-render-mcp", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_projectFolder)) Directory.Delete(_projectFolder, recursive: true);
    }

    [Fact]
    public async Task A_measure_range_is_drawn_over_its_time_span_and_written_to_the_renders_folder()
    {
        var images = new SpyImages();
        await using var rig = await StartAsync(images);

        var answer = await rig.ReadAsync("render_measures", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 2, toMeasure = 3 });

        var call = Assert.Single(images.Timelines);
        Assert.Equal((2000.0, 6000.0, 2 * McpRenderTool.PixelsPerMeasure, McpRenderTool.TimelineHeight), (call.From, call.To, call.Width, call.Height));
        Assert.Same(rig.Fixture.Arrangement, call.Arrangement);
        Assert.Empty(images.Grips);
        var folder = Path.Combine(_projectFolder, "export", McpRenderTool.FolderName);
        Assert.Equal(folder, answer.GetProperty("folder").GetString());
        var image = Assert.Single(answer.GetProperty("images").EnumerateArray());
        Assert.Equal("timeline", image.GetProperty("kind").GetString());
        var path = image.GetProperty("path").GetString()!;
        Assert.Equal(images.LastPng, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(2 * McpRenderTool.PixelsPerMeasure, image.GetProperty("width").GetInt32());
        Assert.Equal(images.LastPng.Length, image.GetProperty("bytes").GetInt32());
        Assert.False(answer.GetProperty("inline").GetBoolean());
    }

    [Fact]
    public async Task A_hand_shape_draws_its_grip_and_image_true_sends_both_pictures_inline()
    {
        var images = new SpyImages();
        await using var rig = await StartAsync(images);

        var result = await rig.Client.CallToolAsync("render_measures", new Dictionary<string, object?>
        {
            ["arrangement"] = 0, ["arrangementName"] = "Lead", ["fromMeasure"] = 3, ["toMeasure"] = 3, ["handShape"] = "3.1", ["image"] = true
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEqual(true, result.IsError);
        Assert.Same(rig.Fixture.TemplateById(ChartProposalFixture.PowerC), Assert.Single(images.Grips));
        var pictures = result.Content.OfType<ImageContentBlock>().ToList();
        Assert.Equal(2, pictures.Count);
        Assert.All(pictures, p => Assert.Equal("image/png", p.MimeType));
        Assert.Equal(images.LastPng, pictures[1].DecodedData.ToArray());
    }

    [Fact]
    public async Task The_level_asked_for_is_drawn_and_left_out_it_is_the_level_the_other_read_tools_default_to()
    {
        var images = new SpyImages();
        await using var rig = await StartAsync(images);
        var easy = new ChartLevel();
        rig.Fixture.Arrangement.Levels.Insert(0, easy);
        var hard = rig.Fixture.Arrangement.Levels[1];
        rig.Chart.Shown = 1;

        var shown = await rig.ReadAsync("render_measures", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 1, toMeasure = 1 });
        var asked = await rig.ReadAsync("render_measures", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 1, toMeasure = 1, level = 0 });
        var (text, isError) = await rig.CallAsync("render_measures", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 1, toMeasure = 1, level = 5 });

        Assert.Equal([hard, easy], images.Levels);
        Assert.Equal((1, 0), (shown.GetProperty("level").GetInt32(), asked.GetProperty("level").GetInt32()));
        Assert.True(isError, text);
        Assert.Contains("has no level 5", text, StringComparison.Ordinal);
        // The device is readied off the UI thread before every draw.
        Assert.Equal(3, images.Prepared);
    }

    [Theory]
    [InlineData(0, 1, "not in the chart")]
    [InlineData(3, 2, "not in the chart")]
    [InlineData(8, 12, "not in the chart")]
    [InlineData(1, McpRenderTool.MaxMeasures + 1, "at most")]
    public async Task A_bad_range_is_refused_and_nothing_is_drawn(int from, int to, string reason)
    {
        var images = new SpyImages();
        await using var rig = await StartAsync(images);

        var (text, isError) = await rig.CallAsync("render_measures", new { arrangement = 0, arrangementName = "Lead", fromMeasure = from, toMeasure = to });

        Assert.True(isError, text);
        Assert.Contains(reason, text, StringComparison.Ordinal);
        Assert.Empty(images.Timelines);
        Assert.False(Directory.Exists(_projectFolder));
    }

    [Theory]
    [InlineData("2.1", "no hand shape starts at")]
    [InlineData("x", "is not a grid position")]
    public async Task A_hand_shape_that_is_not_there_is_refused(string at, string reason)
    {
        var images = new SpyImages();
        await using var rig = await StartAsync(images);

        var (text, isError) = await rig.CallAsync("render_measures",
            new { arrangement = 0, arrangementName = "Lead", fromMeasure = 1, toMeasure = 2, handShape = at });

        Assert.True(isError, text);
        Assert.Contains(reason, text, StringComparison.Ordinal);
        Assert.Empty(images.Timelines);
    }

    [Fact]
    public async Task A_picture_that_cannot_be_drawn_is_a_tool_error_with_the_reason()
    {
        await using var rig = await StartAsync(new SpyImages { Fail = "no Vulkan device" });

        var (text, isError) = await rig.CallAsync("render_measures", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 1, toMeasure = 1 });

        Assert.True(isError);
        Assert.Contains("no Vulkan device", text, StringComparison.Ordinal);
    }

    private async Task<McpTestRig> StartAsync(IMcpChartImages images)
    {
        var rig = await McpTestRig.StartAsync(images: images);
        rig.Chart.ProjectPath = Path.Combine(_projectFolder, "song.dcproj");
        return rig;
    }

    internal sealed class SpyImages : IMcpChartImages
    {
        public List<(Arrangement Arrangement, double From, double To, int Width, int Height)> Timelines { get; } = [];
        public List<ChartProject?> Projects { get; } = [];
        public List<ChartLevel> Levels { get; } = [];
        public int Prepared { get; private set; }
        public List<ChordTemplate> Grips { get; } = [];
        public byte[] LastPng { get; private set; } = [];
        public string? Fail { get; init; }

        public Task PrepareAsync()
        {
            Prepared++;
            return Task.CompletedTask;
        }

        public McpPng Timeline(Arrangement arrangement, ChartLevel level, double fromMs, double toMs, int width, int height, ChartProject? project = null)
        {
            if (Fail is not null) throw new InvalidOperationException(Fail);
            Timelines.Add((arrangement, fromMs, toMs, width, height));
            Projects.Add(project);
            Levels.Add(level);
            return Png(width, height);
        }

        public McpPng Grip(Arrangement arrangement, ChordTemplate template)
        {
            Grips.Add(template);
            return Png(376, 200);
        }

        private McpPng Png(int width, int height)
        {
            LastPng = [0x89, (byte)'P', (byte)'N', (byte)'G', (byte)(width % 251), (byte)(height % 251)];
            return new McpPng(LastPng, width, height);
        }
    }
}
