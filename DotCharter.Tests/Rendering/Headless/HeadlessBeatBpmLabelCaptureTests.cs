using DotCharter.UI.Graphics.Vulkan2D;

namespace DotCharter.Tests.Rendering.Headless;

/// <summary>
///     Review captures of the beat tempo labels in the bar row (#1513) on a real project: a stepped stretch at the
///     owner's zoom and zoomed out, the same stretch with a tempo ramp, and a hovered beat line, all with the tempo lane
///     open. Writes PNGs for a person to look at. Runs when <c>DOTCHARTER_GPU_TESTS</c> is on, <c>DOTCHARTER_BEAT_BPM_PROJECT</c> names a
///     project file (read from a copy, never written) and <c>DOTCHARTER_BEAT_BPM_CAPTURES</c> a folder for the pictures.
/// </summary>
[Collection("HeadlessGpu")]
public class HeadlessBeatBpmLabelCaptureTests
{
    private const double ZoomedOut = 0.12;

    [Fact]
    public void Captures_the_beat_tempo_labels_on_a_real_project()
    {
        var source = Environment.GetEnvironmentVariable("DOTCHARTER_BEAT_BPM_PROJECT");
        var output = Environment.GetEnvironmentVariable("DOTCHARTER_BEAT_BPM_CAPTURES");
        Assert.SkipWhen(!GoldenFrame.GpuTestsEnabled || string.IsNullOrEmpty(source) || string.IsNullOrEmpty(output),
            "review captures: set DOTCHARTER_GPU_TESTS, DOTCHARTER_BEAT_BPM_PROJECT and DOTCHARTER_BEAT_BPM_CAPTURES.");
        Directory.CreateDirectory(output!);

        using var gpu = new HeadlessVulkanTimelineRenderer(1800, 460);
        var plain = HeadlessTempoLaneCaptureTests.Load(source!);
        HeadlessTempoLaneCaptureTests.Capture(gpu, plain, 29, 37, open: true, output!, "m29-m37_steps_zoom033");
        HeadlessTempoLaneCaptureTests.Capture(gpu, plain, 29, 37, open: true, output!, "m29-m37_steps_zoom012",
            zoom: ZoomedOut);

        var ramped = HeadlessTempoLaneCaptureTests.Load(source!);
        var beats = ramped.Links.Project.Beats;
        var start = TempoRampEdit.BeatIndexOf(beats, 30, 1);
        var end = TempoRampEdit.BeatIndexOf(beats, 36, 1);
        Assert.True(TempoRampEdit.Apply(beats, start, end, 230, new TempoService(new FakeAppLogger())));
        HeadlessTempoLaneCaptureTests.Capture(gpu, ramped, 29, 37, open: true, output!, "m29-m37_ramp_zoom033");
        HeadlessTempoLaneCaptureTests.Capture(gpu, ramped, 29, 37, open: true, output!, "m29-m37_ramp_zoom012",
            zoom: ZoomedOut);

        // Hovering a beat line inside the ramp: its chip names the beat, its tempo and its time signature.
        ramped.Editor.TempoLane.HoverLine(beats, start + 9);
        Assert.StartsWith("M", ramped.Editor.TempoLane.HoveredLineText, StringComparison.Ordinal);
        HeadlessTempoLaneCaptureTests.Capture(gpu, ramped, 31, 32, open: true, output!, "m31_hover_zoom033", firstOnly: true);
    }
}
