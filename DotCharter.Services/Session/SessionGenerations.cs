namespace DotCharter.Services.Session;

/// <summary>The counters and the disposed flag the session, the project opener and the audio
/// loader share, so a newer open or audio load can retire an older one. Fields, because
/// they are passed to <c>Interlocked</c> and <c>Volatile</c> by reference.</summary>
internal sealed class SessionGenerations
{
    public int AudioLoad;
    public int LastFreeAudio;
    public int ProjectOpen;
    public bool Disposed;
}
