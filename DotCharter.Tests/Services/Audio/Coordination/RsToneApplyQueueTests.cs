using System.Collections.Concurrent;
using System.Threading.Channels;
using DotCharter.Services.Audio.Coordination;

namespace DotCharter.Tests.Services.Audio.Coordination;

/// <summary>The latest-wins tone apply worker (#1763).</summary>
public sealed class RsToneApplyQueueTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60); // a deadlock detector, never a budget

    private sealed class Recorder
    {
        public readonly ConcurrentQueue<string> Applied = new();
        public readonly ConcurrentQueue<string> Glided = new();
        public readonly ManualResetEventSlim FirstApplyEntered = new();
        public readonly ManualResetEventSlim ReleaseFirstApply = new(initialState: true);

        public void Apply(string key)
        {
            if (Applied.IsEmpty)
            {
                FirstApplyEntered.Set();
                ReleaseFirstApply.Wait(Patience);
            }

            Applied.Enqueue(key);
        }

        public Task Glide(string key, ChannelReader<RsToneApplyRequest> reader, CancellationToken token)
        {
            Glided.Enqueue(key);
            return Task.CompletedTask;
        }
    }

    private static void WaitFor(Func<bool> condition) =>
        Assert.True(SpinWait.SpinUntil(condition, Patience), "the worker never got there");

    [Fact]
    public void RapidSwitchesCoalesceAndTheLatestWins()
    {
        var rec = new Recorder();
        rec.ReleaseFirstApply.Reset();
        var queue = new RsToneApplyQueue(logger: null);
        queue.Start(rec.Apply, rec.Glide);

        queue.RequestApply("a");
        Assert.True(rec.FirstApplyEntered.Wait(Patience, TestContext.Current.CancellationToken));
        queue.RequestApply("b");
        queue.RequestApply("c");
        rec.ReleaseFirstApply.Set();

        WaitFor(() => rec.Applied.Contains("c"));
        Assert.Equal(["a", "c"], rec.Applied.ToArray());
    }

    [Fact]
    public void AGlideNeverDisplacesAQueuedSwitch()
    {
        var rec = new Recorder();
        rec.ReleaseFirstApply.Reset();
        var queue = new RsToneApplyQueue(logger: null);
        queue.Start(rec.Apply, rec.Glide);

        queue.RequestApply("a");
        Assert.True(rec.FirstApplyEntered.Wait(Patience, TestContext.Current.CancellationToken));
        queue.RequestApply("b");
        queue.RequestGlide("a"); // the channel is not empty: dropped
        rec.ReleaseFirstApply.Set();

        WaitFor(() => rec.Applied.Count == 2);
        Assert.Equal(["a", "b"], rec.Applied.ToArray());
        Assert.Empty(rec.Glided);
    }

    [Fact]
    public void AGlideOnAnEmptyChannelReachesTheGlideHandler()
    {
        var rec = new Recorder();
        var queue = new RsToneApplyQueue(logger: null);
        queue.Start(rec.Apply, rec.Glide);

        queue.RequestGlide("");    // no live tone: nothing to glide
        queue.RequestGlide("lead");

        WaitFor(() => rec.Glided.Count == 1);
        Assert.Equal(["lead"], rec.Glided.ToArray());
        Assert.Empty(rec.Applied);
    }

    [Fact]
    public async Task ADetachedQueueStopsItsWorkerAndTakesNoMoreRequests()
    {
        var rec = new Recorder();
        var queue = new RsToneApplyQueue(logger: null);
        queue.Start(rec.Apply, rec.Glide);
        Assert.True(queue.IsRunning);

        var detached = queue.Detach();
        Assert.False(queue.IsRunning);
        detached.Signal();
        await detached.Worker!.WaitAsync(Patience, TestContext.Current.CancellationToken);

        queue.RequestApply("late");
        Assert.Empty(rec.Applied);
        detached.Cts!.Dispose();
    }
}
