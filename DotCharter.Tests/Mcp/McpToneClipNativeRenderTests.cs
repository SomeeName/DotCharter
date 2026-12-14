using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using DotCharter.Services.Ai.Match;
using DotCharter.Tests.Services.Editing.Proposals;
using JuceSharp;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     <c>render_tone_clip</c> (#1384) through the real device-less engine (<see cref="NullDeviceRigHost" />): the same
///     stock riff through a tone with its amp's gain at the bottom and through an edit that turns it up gives two
///     different files, and the turned-up one is brighter. Skips where the native DLL cannot load.
/// </summary>
[Collection("NativeEngine")]
public sealed class McpToneClipNativeRenderTests : IDisposable
{
    private readonly string _projectFolder = Path.Combine(Path.GetTempPath(), "dc-toneclip-native", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_projectFolder)) Directory.Delete(_projectFolder, recursive: true);
    }

    [Fact]
    public async Task Turning_the_amp_gain_up_gives_a_brighter_clip()
    {
        Assert.SkipUnless(NativeLibrary.TryLoad("juce_sharp", typeof(JuceAudioEngine).Assembly, null, out _), "juce_sharp.dll is not loadable here");
        using var host = new NullDeviceRigHost();
        NativeRequirement.SkipWhenUnavailable(!host.IsAvailable, "the offline rig is not available: " + host.Describe());

        var f = new ChartProposalFixture();
        var gain = ToneProposalFixture.Amp.Knobs!.First(k => k.Key.Contains("Gain", StringComparison.OrdinalIgnoreCase));
        var tone = ToneProposalFixture.AddTone(f.Project, "crunch");
        var body = JsonNode.Parse(tone.Json)!;
        body["GearList"]!["Amp"]!["KnobValues"]![gain.Key] = gain.MinValue;
        tone.Json = body.ToJsonString();
        await using var rig = await McpTestRig.StartAsync(f, offlineRig: host);
        rig.Chart.ProjectPath = Path.Combine(_projectFolder, "song.dcproj");

        var answer = await rig.ReadAsync("render_tone_clip", new
        {
            key = "crunch",
            seconds = 3.0,
            edit = new { gear = new[] { new { slot = "Amp", knobs = new[] { new { knob = gain.Key, value = gain.MaxValue } } } } }
        });

        var clips = answer.GetProperty("clips").EnumerateArray().ToDictionary(c => c.GetProperty("label").GetString()!);
        var current = clips["current"].GetProperty("summary");
        var proposed = clips["proposed"].GetProperty("summary");
        Assert.NotEqual(File.ReadAllBytes(clips["current"].GetProperty("path").GetString()!),
            File.ReadAllBytes(clips["proposed"].GetProperty("path").GetString()!));
        var report = answer.GetProperty("difference").ToString();
        // Brighter, not necessarily louder: the converted rig's trailing gain is a loudness estimate that turns a
        // driven amp down again, so the level may move either way while the top end clearly grows.
        Assert.True(Band(proposed, "high") > Band(current, "high") + 3, "the top end did not grow: " + report);
        Assert.True(Number(proposed, "centroidHz") > Number(current, "centroidHz"), "not brighter: " + report);
        Assert.True(Number(current, "rmsDb") > -60, "the current clip is silent: " + current);
    }

    private static double Number(JsonElement summary, string name) => summary.GetProperty(name).GetDouble();

    private static double Band(JsonElement summary, string name) =>
        summary.GetProperty("bands").EnumerateArray().Single(b => b.GetProperty("name").GetString() == name).GetProperty("levelDb").GetDouble();
}
