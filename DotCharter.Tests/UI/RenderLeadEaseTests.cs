using System.Text.RegularExpressions;
using DotCharter.UI.Controls;

namespace DotCharter.Tests.UI;

/// <summary>
///     The visual lead's ONE rule for both render clocks (#112, #1236): exactly 0
///     while paused (the 3D highway added the live lead unconditionally, so every
///     idle frame of a paused highway landed at a slightly different time and the
///     notes crept and flickered), eased IN after Play, then the live lead. Nothing
///     eases out on pause: the pause parks AT the drawn playhead, lead included.
/// </summary>
public sealed class RenderLeadEaseTests
{
    [Fact]
    public void WhilePlaying_AfterTheRamp_TheLiveLeadApplies()
    {
        var ease = new RenderLeadEase();
        ease.Resolve(true, 30.0, 1000);
        Assert.Equal(30.0, ease.Resolve(true, 30.0, 1000 + RenderLeadEase.RampMs));
        Assert.Equal(31.5, ease.Resolve(true, 31.5, 1016 + RenderLeadEase.RampMs));
        Assert.False(ease.IsEasing);
    }

    /// <summary>A parked playhead is drawn at its own time, from the first paused
    /// frame on, whatever the lead's EMA does between idle frames.</summary>
    [Fact]
    public void Paused_TheLeadIsExactlyZero_FromTheFirstPausedFrame()
    {
        var ease = new RenderLeadEase();
        ease.Resolve(true, 40.0, 1000);
        ease.Resolve(true, 40.0, 1000 + RenderLeadEase.RampMs);
        for (var i = 0; i < 50; i++)
            Assert.Equal(0.0, ease.Resolve(false, 20.0 + i * 0.37, 2000 + i * 7));
        Assert.False(ease.IsEasing);

        var neverPlayed = new RenderLeadEase();
        Assert.Equal(0.0, neverPlayed.Resolve(false, 45.0, 5));
    }

    /// <summary>On Play the lead comes in as lead × (1 − (1 − t)²) over RampMs, so
    /// the first playing frame is drawn at the parked position, not one lead past it.</summary>
    [Fact]
    public void OnPlay_TheLeadEasesIn()
    {
        var ease = new RenderLeadEase();
        Assert.Equal(0.0, ease.Resolve(false, 40.0, 1000));
        Assert.Equal(0.0, ease.Resolve(true, 40.0, 2000), 6);                                          // t = 0
        Assert.True(ease.IsEasing);
        Assert.Equal(40.0 * 0.75, ease.Resolve(true, 40.0, 2000 + RenderLeadEase.RampMs / 2), 6);     // t = 0.5
        Assert.Equal(40.0, ease.Resolve(true, 40.0, 2000 + RenderLeadEase.RampMs));
        Assert.False(ease.IsEasing);
    }

    /// <summary>Both render clocks go through the rule; neither adds the lead itself.</summary>
    [Fact]
    public void BothRenderers_ResolveTheLeadThroughTheSharedRule()
    {
        var driver = StripComments(Preview3DRenderDriverSource.ReadAllText());
        Assert.Contains("_leadEase.Resolve(", driver);
        Assert.DoesNotMatch(@"localTimeMs\s*\+=\s*VisualLeadTiming\.EffectiveLeadMs", driver);
        Assert.Contains("_leadEase.IsEasing", driver);

        var timeline = Code("DotCharter.UI/Controls/ChartRenderer.cs");
        Assert.Contains("_leadEase.Resolve(", timeline);
        Assert.Contains("_leadEase.IsEasing", timeline);
    }

    private static string Code(string relativePath) =>
        StripComments(UiSourceTree.ReadAllText(Path.Combine(TestPaths.RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar))));

    private static string StripComments(string source)
    {
        source = Regex.Replace(source, @"/\*.*?\*/", "", RegexOptions.Singleline);
        return Regex.Replace(source, @"//[^\r\n]*", "");
    }
}
