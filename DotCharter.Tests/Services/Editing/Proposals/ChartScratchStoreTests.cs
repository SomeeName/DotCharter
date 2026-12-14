using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     The scratch store holds at most <see cref="ChartScratchStore.MaxOpen" /> copies, drops one after
///     <see cref="ChartScratchStore.IdleLimit" /> without use, and keeps each client's scratches to that client.
/// </summary>
public sealed class ChartScratchStoreTests
{
    [Fact]
    public void Scratches_are_capped_expire_when_idle_and_belong_to_their_client()
    {
        var fixture = new ChartProposalFixture();
        var clock = new Clock();
        var store = new ChartScratchStore(clock);
        var opened = Enumerable.Range(0, ChartScratchStore.MaxOpen).Select(i => store.Open("a", fixture.Project, out _)!).ToList();

        Assert.Null(store.Open("a", fixture.Project, out var refusal));
        Assert.Contains("close_scratch", refusal, StringComparison.Ordinal);
        Assert.Null(store.Get("b", opened[0].Id));
        Assert.False(store.Close("b", opened[0].Id));
        Assert.NotSame(fixture.Project, opened[0].Project);

        clock.Now += ChartScratchStore.IdleLimit / 2;
        Assert.NotNull(store.Get("a", opened[0].Id));
        clock.Now += ChartScratchStore.IdleLimit / 2 + TimeSpan.FromSeconds(1);

        Assert.Equal(1, store.Count);
        Assert.NotNull(store.Get("a", opened[0].Id));
        Assert.Null(store.Get("a", opened[1].Id));
        Assert.NotNull(store.Open("a", fixture.Project, out _));
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
