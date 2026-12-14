namespace DotCharter.Presentation.Screens.Editor.InspectorV2;

/// <summary>
///     Writes each Sound panel edit the moment it is made, as its own undo step, while edits are not staged for Apply.
///     A first fret digit that a second one could still join waits for it (or for <paramref name="join" /> to pass), so
///     typing 12 is one step; edits made inside <see cref="AsOne" /> are written together; an edit the chart refuses is
///     taken back, so the panel never shows what the chart does not hold.
/// </summary>
/// <param name="clock">Times the wait for a second digit.</param>
/// <param name="join">How long a first digit waits for a second one.</param>
/// <param name="stages">True while edits wait for Apply; then nothing is written here.</param>
/// <param name="pending">How many edits are waiting.</param>
/// <param name="write">Writes the waiting edits as one undo step; true when it wrote.</param>
/// <param name="revert">Takes the waiting edits back.</param>
/// <param name="digitDone">Forgets the held first digit once it is written.</param>
internal sealed class InspectorSoundAtOnce(TimeProvider clock, TimeSpan join, Func<bool> stages, Func<int> pending, Func<bool> write,
    Action revert, Action digitDone) : IDisposable
{
    private int _hold;
    private bool _writing;
    private bool _typingDigit;
    private ITimer? _joinTimer;

    /// <summary>Runs a write or a commit of the waiting edits so the change it makes is not written a second time.</summary>
    public void Writing(Action writeNow)
    {
        _writing = true;
        try
        {
            writeNow();
        }
        finally
        {
            _writing = false;
        }
    }

    /// <summary>Called whenever the waiting edits change.</summary>
    public void OnEdited()
    {
        if (stages() || _hold > 0 || _writing || pending() == 0) return;
        if (_typingDigit)
        {
            WaitForDigit();
            return;
        }
        Stop();
        if (!write()) revert();
    }

    /// <summary>Runs several edits as one: they are written together once the last is made.</summary>
    public void AsOne(Action edits)
    {
        _hold++;
        try
        {
            edits();
        }
        finally
        {
            _hold--;
        }
        OnEdited();
    }

    /// <summary>Makes a typed fret's edit; one a second digit could still join (<paramref name="canJoin" />) waits for it.</summary>
    public void Digit(bool canJoin, Action edit)
    {
        _typingDigit = canJoin;
        try
        {
            edit();
        }
        finally
        {
            _typingDigit = false;
        }
    }

    /// <summary>A held first digit is final: it is written now.</summary>
    public void EndTyping()
    {
        if (_joinTimer is null) return;
        Stop();
        digitDone();
        OnEdited();
    }

    /// <summary>Stops waiting for a second digit without writing.</summary>
    public void Stop()
    {
        _joinTimer?.Dispose();
        _joinTimer = null;
    }

    public void Dispose() => Stop();

    private void WaitForDigit()
    {
        Stop();
        var context = SynchronizationContext.Current;
        _joinTimer = clock.CreateTimer(_ =>
        {
            if (context is null) EndTyping();
            else context.Post(_ => EndTyping(), null);
        }, null, join, Timeout.InfiniteTimeSpan);
    }
}
