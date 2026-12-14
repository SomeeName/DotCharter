namespace DotCharter.Tone.Audio;

/// <summary>How a <see cref="BoundedNativeCall" /> ended.</summary>
/// <param name="Completed">False when the call was still running at the deadline.</param>
/// <param name="Result">The call's result; default when it did not complete.</param>
internal readonly record struct BoundedNativeCallResult<T>(bool Completed, T? Result);

/// <summary>
///     Runs a native call that a driver may never return from on its own background thread and
///     waits for it with a deadline. On expiry the caller gets "not completed" and goes on; the
///     thread stays parked in the driver, which costs one thread instead of the caller. A device
///     reopen once sat in an ASIO driver for good and held the device watchdog, the app's
///     shutdown and the process with it. An exception from the call is rethrown on the caller.
/// </summary>
internal static class BoundedNativeCall
{
    public static BoundedNativeCallResult<T> Run<T>(Func<T> call, TimeSpan budget, string name)
    {
        var task = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { task.SetResult(call()); }
            catch (Exception ex) { task.SetException(ex); }
        })
        {
            IsBackground = true,
            Name = name,
        };
        thread.Start();
        // A wait handle, not Task.Wait: a faulted call must rethrow its own exception below.
        if (!((IAsyncResult)task.Task).AsyncWaitHandle.WaitOne(budget)) return new BoundedNativeCallResult<T>(false, default);
        return new BoundedNativeCallResult<T>(true, task.Task.GetAwaiter().GetResult());
    }
}
