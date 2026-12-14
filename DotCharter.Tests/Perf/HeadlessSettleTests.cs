namespace DotCharter.Tests.Perf;

/// <summary>Deterministic pins for <see cref="HeadlessSettle.Until" />'s failure message (#1698).</summary>
public sealed class HeadlessSettleTests
{
    [Fact]
    public void Until_failure_namesWhatItWaitedFor()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            HeadlessSettle.Until(null!, () => false, "the chord chip to appear", maxPasses: 0));
        Assert.Contains("the chord chip to appear", ex.Message);
    }
}
