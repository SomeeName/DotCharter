using DotCharter.UI.Platform;

namespace DotCharter.Tests.UI;

/// <summary>#1267: the snapping rules behind the Tone designer's gear and volume sliders.</summary>
public sealed class SliderSnapMathTests
{
    [Theory]
    [InlineData(36.57, 37)]
    [InlineData(36.4, 36)]
    [InlineData(0.2, 0)]
    [InlineData(99.9, 100)]
    public void ANormalDrag_LandsOnAWholeStep(double raw, double expected) =>
        Assert.Equal(expected, SliderSnapMath.Snap(raw, 0.1, 0, 100, fine: false));

    [Fact]
    public void ANormalDrag_UsesTheKnobsOwnStep_WhenItIsCoarserThanWhole() =>
        Assert.Equal(25, SliderSnapMath.Snap(37, 25, 0, 100, fine: false));

    [Fact]
    public void ACoarseStep_CountsFromTheKnobsMinimum() =>
        Assert.Equal(12, SliderSnapMath.Snap(11, 4, 4, 100, fine: false));

    [Fact]
    public void ASmallRange_KeepsTheKnobsOwnFineStep() =>
        Assert.Equal(0.25, SliderSnapMath.Snap(0.27, 0.25, 0, 1, fine: false));

    [Fact]
    public void AFineDrag_LandsOnTenths() =>
        Assert.Equal(36.6, SliderSnapMath.Snap(36.57, 1, 0, 100, fine: true));

    [Fact]
    public void ASnap_NeverLeavesTheRange() =>
        Assert.Equal(-5, SliderSnapMath.Snap(-9, 1, -5, 5, fine: false));

    [Fact]
    public void AnArrowKey_MovesOneWholeStep_FromAValueOnTheGrid()
    {
        Assert.Equal(37, SliderSnapMath.Step(36, 1, 0.1, 0, 100, fine: false));
        Assert.Equal(35, SliderSnapMath.Step(36, -1, 0.1, 0, 100, fine: false));
    }

    [Fact]
    public void AnArrowKey_FromAnImportedOffGridValue_GoesToTheNextWholeStepThatWay()
    {
        Assert.Equal(37, SliderSnapMath.Step(36.57, 1, 1, 0, 100, fine: false));
        Assert.Equal(36, SliderSnapMath.Step(36.57, -1, 1, 0, 100, fine: false));
    }

    [Fact]
    public void ShiftArrow_MovesATenth_WithoutFloatingPointDrift()
    {
        var value = 36.0;
        for (var i = 0; i < 3; i++) value = SliderSnapMath.Step(value, 1, 1, 0, 100, fine: true);
        Assert.Equal(36.3, value);
    }

    [Fact]
    public void AnArrowKey_StopsAtTheEnds()
    {
        Assert.Equal(100, SliderSnapMath.Step(100, 1, 1, 0, 100, fine: false));
        Assert.Equal(0, SliderSnapMath.Step(0.05, -1, 1, 0, 100, fine: true));
    }

    [Fact]
    public void ACoarseKnob_StepsByItsOwnStep() =>
        Assert.Equal(50, SliderSnapMath.Step(25, 1, 25, 0, 100, fine: false));
}
