using System.Threading.Channels;

namespace DotCharter.Services.Audio.Coordination;

/// <summary>One apply request for the worker: a tone switch, or a glide of the
/// live tone's trailing gain to its freshly measured level.</summary>
internal readonly record struct RsToneApplyRequest(string Key, bool Glide);

/// <summary>
///     The single-consumer, latest-wins apply worker a tone driver runs while it owns
///     the rig: rapid ToneChange clusters coalesce into one apply, and every apply
///     runs OFF the UI thread. A glide is only queued onto an EMPTY channel, so it can
///     never displace a queued tone switch; a switch may displace a queued glide.
/// </summary>
internal sealed class RsToneApplyQueue(IAppLogger? logger)
{
    private readonly object _requestGate = new();
    private Channel<RsToneApplyRequest>? _applyChannel;
    private Task? _worker;
    private CancellationTokenSource? _workerCts;

    /// <summary>The worker taken off a stopped queue: signal it, then await it off the UI thread.</summary>
    public readonly record struct Detached(Channel<RsToneApplyRequest>? Channel, Task? Worker, CancellationTokenSource? Cts)
    {
        /// <summary>Completes the channel and cancels the worker; never throws.</summary>
        public void Signal()
        {
            try { Channel?.Writer.TryComplete(); } catch { /* already completed */ }
            try { Cts?.Cancel(); } catch { /* disposed */ }
        }
    }

    /// <summary>True between <see cref="Start" /> and <see cref="Detach" />.</summary>
    public bool IsRunning => _applyChannel is not null;

    /// <summary>Starts the worker. <paramref name="glide" /> gets the run's own reader,
    /// so it can stop at the first newer request.</summary>
    public void Start(Action<string> apply,
        Func<string, ChannelReader<RsToneApplyRequest>, CancellationToken, Task> glide)
    {
        _workerCts = new CancellationTokenSource();
        _applyChannel = Channel.CreateBounded<RsToneApplyRequest>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });
        var reader = _applyChannel.Reader;
        var token = _workerCts.Token;
        _worker = Task.Run(() => RunAsync(reader, token, apply, glide));
    }

    /// <summary>A tone switch (latest wins; may displace a queued glide).</summary>
    public void RequestApply(string key)
    {
        lock (_requestGate) _applyChannel?.Writer.TryWrite(new RsToneApplyRequest(key, Glide: false));
    }

    /// <summary>Queues a glide of the LIVE tone <paramref name="key" /> — but only onto
    /// an empty channel, so it can never displace a queued tone switch.</summary>
    public void RequestGlide(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        lock (_requestGate)
        {
            if (_applyChannel is not { } channel || channel.Reader.TryPeek(out _)) return;
            channel.Writer.TryWrite(new RsToneApplyRequest(key, Glide: true));
        }
    }

    /// <summary>Takes the worker off the queue without signalling it yet.</summary>
    public Detached Detach()
    {
        var detached = new Detached(_applyChannel, _worker, _workerCts);
        _worker = null;
        _workerCts = null;
        _applyChannel = null;
        return detached;
    }

    private async Task RunAsync(ChannelReader<RsToneApplyRequest> reader, CancellationToken token,
        Action<string> apply, Func<string, ChannelReader<RsToneApplyRequest>, CancellationToken, Task> glide)
    {
        try
        {
            await foreach (var request in reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                if (request.Glide) await glide(request.Key, reader, token).ConfigureAwait(false);
                else apply(request.Key);
            }
        }
        catch (OperationCanceledException) { /* the driver stopped us */ }
        catch (Exception ex)
        {
            logger?.Warning(AppLogCategory.Audio, "RsTone: apply worker faulted.", ex);
        }
    }
}
