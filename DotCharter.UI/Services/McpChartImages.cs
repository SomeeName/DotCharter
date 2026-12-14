using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using DotCharter.Mcp;
using DotCharter.Services.Editing.Proposals;
using DotCharter.UI.Controls;
using DotCharter.UI.Controls.Themes;
using DotCharter.UI.Graphics.Vulkan2D;
using DotCharter.UI.Input;
using DotCharter.UI.ViewModels.Editor;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using ProjectState = DotCharter.Services.State.ProjectState;

namespace DotCharter.UI.Services;

/// <summary>
///     The pictures of the MCP <c>render_measures</c> tool. The timeline is drawn by a DETACHED
///     <see cref="ChartRenderer" /> over the editor's own view model (another arrangement through
///     <see cref="ChartRenderer.OverrideArrangement" />, as a stacked row does) into a headless Vulkan image of its own:
///     the same layers, snapshot and waveform as the editor's frame, on the level asked for, without touching the visible
///     timeline's surface, view or zoom. The Vulkan device behind it is made ONCE, off the UI thread when the caller
///     awaits <see cref="PrepareAsync" /> first, and kept until the app disposes this singleton. The fingering board is a detached <see cref="ColumnFlowFretboard" /> (the Inspector's Shape page board),
///     laid out by hand and drawn into a <see cref="RenderTargetBitmap" />. Neither is ever put into a window. UI thread only.
/// </summary>
internal sealed class McpChartImages(Func<ChartEditorViewModel> editor, Func<TransportViewModel> transport, ProjectState state, IAppLogger logger)
    : IMcpChartImages, IDisposable
{
    /// <summary>How wide the fingering board is drawn, in pixels.</summary>
    public const int GripWidth = 360;

    /// <summary>The image the one offscreen renderer is made with: the largest timeline <c>render_measures</c> asks for (8 × 360 by 420).</summary>
    public const int GpuWidth = 2880;

    /// <inheritdoc cref="GpuWidth" />
    public const int GpuHeight = 420;

    private const int GripPadding = 8;

    private readonly Lock _gate = new();
    private Task<HeadlessVulkanTimelineRenderer>? _gpu;
    private bool _disposed;

    /// <summary>How many Vulkan renderers this has made; one for the app's life unless a picture outgrows it or a device failed.</summary>
    public int DevicesCreated { get; private set; }

    /// <summary>
    ///     Registers the app's one <see cref="IMcpChartImages" />: a singleton, so its offscreen Vulkan device lives as long as
    ///     the app and the container disposes it. Kept here so the composition root stays inside its size ceiling.
    /// </summary>
    internal static void Register(IServiceCollection services)
    {
        services.AddSingleton<IMcpChartImages>(sp => new McpChartImages(sp.GetRequiredService<ChartEditorViewModel>,
            sp.GetRequiredService<TransportViewModel>, sp.GetRequiredService<ProjectState>(), sp.GetRequiredService<IAppLogger>()));
        // The proposal card's before/after pictures draw through the same images.
        services.AddSingleton(sp => new ProposalPictures(sp.GetRequiredService<ChartProposalHost>(), sp.GetRequiredService<IMcpChartImages>()));
    }

    public Task PrepareAsync()
    {
        Task<HeadlessVulkanTimelineRenderer> task;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            task = _gpu ??= Task.Run(() => NewGpu(GpuWidth, GpuHeight));
        }

        // A device that cannot be made is reported by the drawing call that needs it, with the reason.
        return task.ContinueWith(static _ => { }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    public McpPng Timeline(Arrangement arrangement, ChartLevel level, double fromMs, double toMs, int width, int height, ChartProject? project = null)
    {
        var clock = Stopwatch.StartNew();
        var gpu = Gpu(width, height, out var made);
        var chart = editor();
        var active = ReferenceEquals(arrangement, chart.ActiveArrangement);
        var renderer = new ChartRenderer
        {
            Editor = chart,
            Transport = transport(),
            OverrideArrangement = active ? null : arrangement,
            // The editor's own pick stays for the level it shows; any other level is drawn from that level's lists.
            OffscreenLevel = active && ReferenceEquals(level, state.ActiveLevel) ? null : level,
            OffscreenProject = project is null || ReferenceEquals(project, chart.ActiveProject) ? null : project,
            WaveformData = state.WaveformData,
            ShowWaveform = state.ShowWaveform
        };
        byte[] pixels;
        try
        {
            pixels = renderer.RenderOffscreen(gpu, fromMs, toMs, width, height, state.LeftyFlip, state.InvertStrings);
        }
        catch (Exception e) when (e is not (OutOfMemoryException or InvalidOperationException))
        {
            throw new InvalidOperationException($"the timeline could not be drawn offscreen ({e.Message})", e);
        }

        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
        var png = new McpPng(Png(bitmap), width, height);
        logger.Info(AppLogCategory.Mcp, string.Create(CultureInfo.InvariantCulture,
            $"render_measures: timeline {width} x {height} drawn in {clock.Elapsed.TotalMilliseconds:F1} ms on the UI thread{(made ? " (made the Vulkan device here)" : "")}"));
        return png;
    }

    public void Dispose()
    {
        Task<HeadlessVulkanTimelineRenderer>? task;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            task = _gpu;
            _gpu = null;
        }

        // A device still being made is disposed when it is ready.
        task?.ContinueWith(static t => t.Result.Dispose(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
    }

    // The long-lived renderer, made here when PrepareAsync was not awaited, after a failed device, or when a picture is
    // larger than the one it has.
    private HeadlessVulkanTimelineRenderer Gpu(int width, int height, out bool made)
    {
        Task<HeadlessVulkanTimelineRenderer>? task;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            task = _gpu;
        }

        HeadlessVulkanTimelineRenderer? gpu = null;
        if (task is not null)
        {
            try
            {
                gpu = task.GetAwaiter().GetResult();
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                logger.Warning(AppLogCategory.Mcp, "render_measures: the offscreen Vulkan device could not be made; trying again", e);
            }
        }

        made = gpu is null || gpu.Width < width || gpu.Height < height;
        if (!made) return gpu!;
        gpu?.Dispose();
        try
        {
            gpu = NewGpu(Math.Max(width, GpuWidth), Math.Max(height, GpuHeight));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            lock (_gate) _gpu = null;
            throw new InvalidOperationException($"the timeline could not be drawn offscreen ({e.Message})", e);
        }

        lock (_gate) _gpu = Task.FromResult(gpu);
        return gpu;
    }

    private HeadlessVulkanTimelineRenderer NewGpu(int width, int height)
    {
        var gpu = new HeadlessVulkanTimelineRenderer(width, height);
        lock (_gate) DevicesCreated++;
        return gpu;
    }

    public McpPng Grip(Arrangement arrangement, ChordTemplate template)
    {
        var chord = new Chord { TemplateId = template.Id };
        foreach (var (stringIndex, fret) in template.Frets)
            chord.ChordNotes.Add(new ChordNote { StringIndex = stringIndex, Fret = fret });
        var board = new ColumnFlowFretboard
        {
            Role = ChordBoxRole.ReadOnly,
            Chord = chord,
            Template = template,
            StringCount = StringDigitTargeting.StringCountOf(arrangement),
            ColorLayout = StringColorLayout.Of(arrangement),
            Capo = arrangement.Capo,
            FlipStrings = state.InvertStrings,
            TuningNames = TuningDisplayNames.For(arrangement),
            Width = GripWidth
        };
        var host = new Border { Background = new SolidColorBrush(ChartTheme.BottomMarginBgColor), Padding = new Thickness(GripPadding), Child = board };
        host.Measure(Size.Infinity);
        host.Arrange(new Rect(host.DesiredSize));
        var size = new PixelSize((int)Math.Ceiling(host.DesiredSize.Width), (int)Math.Ceiling(host.DesiredSize.Height));
        using var target = new RenderTargetBitmap(size);
        target.Render(host);
        using var bitmap = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        bitmap.Erase(SKColors.Transparent);
        target.CopyPixels(new PixelRect(size), bitmap.GetPixels(), bitmap.ByteCount, bitmap.RowBytes);
        return new McpPng(Png(bitmap), size.Width, size.Height);
    }

    private static byte[] Png(SKBitmap bitmap)
    {
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
