using System.Globalization;
using System.Runtime.InteropServices;

namespace DotCharter.Tone.Audio.Tonelab;

/// <summary>Where the game is with the last tone it accepted.</summary>
public enum TonelabToneLoadState
{
    /// <summary>Nothing tells: an older tonelab without <c>tone state</c> and no log to read.</summary>
    Unknown,

    /// <summary>The game took the tone but its amp slot has not built it yet.</summary>
    Pending,

    /// <summary>The game plays the tone.</summary>
    Active,

    /// <summary>The game gave up on the tone (its own 10 s limit); it plays its fallback, usually clean.</summary>
    Failed,

    /// <summary>No tone is waiting (tonelab answered <c>ok idle</c>).</summary>
    Idle
}

/// <summary>One report about a tone's load; <see cref="Key" /> is the tone key the game names, empty when it names none.</summary>
public readonly record struct TonelabToneLoad(TonelabToneLoadState State, string Key)
{
    public static TonelabToneLoad Unknown { get; } = new(TonelabToneLoadState.Unknown, "");

    /// <summary>Whether this report speaks about <paramref name="key" /> (a report without a key speaks about the last tone).</summary>
    public bool IsAbout(string key) => Key.Length == 0 || string.Equals(Key, key, StringComparison.Ordinal);
}

/// <summary>
///     Reads the game's answer about a tone it accepted. <c>ok applied</c> only means the pipe took the file: the game builds the
///     tone later on its own thread, and that build can hang for good (the owner heard a clean tone for an hour). Two
///     sources, the pipe first:
///     <list type="bullet">
///         <item><c>tone state</c> → <c>ok active &lt;key&gt;</c> / <c>ok pending &lt;key&gt; &lt;ms&gt;</c> / <c>ok failed &lt;key&gt;</c> /
///         <c>ok idle</c>. A tonelab without the command answers <c>err unknown-command</c>.</item>
///         <item>tonelab's own log (a game DotCharter started): <c>tone: apply OK key=K</c>, then <c>tone: active key=K</c> or
///         <c>tone: load pending &gt; 10000 ms key=K</c>; the last such line after this pid's load line wins.</item>
///     </list>
///     Pure over the text; the session asks and reacts.
/// </summary>
public static class TonelabToneLoadReports
{
    /// <summary>How long a tone may stay pending before DotCharter calls it not loaded: past tonelab's three 2-second kicks.</summary>
    public static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(8);

    /// <summary>How often the load is asked while a tone is pending.</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>The pipe command; an older tonelab answers <c>err unknown-command</c>.</summary>
    public const string Command = "tone state";

    private const string LoadedMarker = "loaded into pid ";
    private const string ApplyMarker = "tone: apply OK key=";
    private const string ActiveMarker = "tone: active key=";
    private const string FailedMarker = "tone: load pending > 10000 ms key=";

    /// <summary>The reply to <see cref="Command" />; anything else than one of its four shapes is <see cref="TonelabToneLoadState.Unknown" />.</summary>
    public static TonelabToneLoad ParseReply(TonelabResult reply)
    {
        if (!reply.IsOk) return TonelabToneLoad.Unknown;
        var words = reply.Detail.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words switch
        {
            ["active", var key] => new TonelabToneLoad(TonelabToneLoadState.Active, key),
            ["pending", var key, ..] => new TonelabToneLoad(TonelabToneLoadState.Pending, key),
            ["failed", var key] => new TonelabToneLoad(TonelabToneLoadState.Failed, key),
            ["idle"] => new TonelabToneLoad(TonelabToneLoadState.Idle, ""),
            _ => TonelabToneLoad.Unknown
        };
    }

    /// <summary>The newest tone line of <paramref name="processId" /> in tonelab's log; Unknown when the log has none (or is another game's).</summary>
    public static TonelabToneLoad FromLog(string? log, int processId)
    {
        if (string.IsNullOrEmpty(log)) return TonelabToneLoad.Unknown;
        var loaded = LoadedMarker + processId.ToString(CultureInfo.InvariantCulture);
        var result = TonelabToneLoad.Unknown;
        var ours = false;
        foreach (var raw in log.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var at = line.IndexOf(LoadedMarker, StringComparison.Ordinal);
            if (at >= 0)
            {
                ours = line.AsSpan(at).StartsWith(loaded, StringComparison.Ordinal) && IsWordEnd(line, at + loaded.Length);
                result = TonelabToneLoad.Unknown;
                continue;
            }

            if (!ours) continue;
            if (KeyAfter(line, ApplyMarker) is { } applied) result = new TonelabToneLoad(TonelabToneLoadState.Pending, applied);
            else if (KeyAfter(line, ActiveMarker) is { } active) result = new TonelabToneLoad(TonelabToneLoadState.Active, active);
            else if (KeyAfter(line, FailedMarker) is { } failed) result = new TonelabToneLoad(TonelabToneLoadState.Failed, failed);
        }

        return result;
    }

    /// <summary>
    ///     Asks <paramref name="query" /> every <see cref="PollInterval" /> until the game reports <paramref name="key" /> active
    ///     (Active), gives up on it or keeps it pending past <see cref="LoadTimeout" /> (Failed). A game that never says anything
    ///     stays Unknown: no source, no alarm.
    /// </summary>
    public static async Task<TonelabToneLoadState> WatchAsync(string key, Func<CancellationToken, Task<TonelabToneLoad>> query,
        Func<TimeSpan, CancellationToken, Task> delay, Func<DateTime> clock, CancellationToken ct)
    {
        var start = clock();
        var heard = false;
        while (true)
        {
            await delay(PollInterval, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var report = await query(ct).ConfigureAwait(false);
            if (report.State != TonelabToneLoadState.Unknown) heard = true;
            if (report.IsAbout(key))
            {
                if (report.State == TonelabToneLoadState.Active) return TonelabToneLoadState.Active;
                if (report.State == TonelabToneLoadState.Failed) return TonelabToneLoadState.Failed;
            }

            if (clock() - start >= LoadTimeout) return heard ? TonelabToneLoadState.Failed : TonelabToneLoadState.Unknown;
        }
    }

    private static string? KeyAfter(string line, string marker)
    {
        var at = line.IndexOf(marker, StringComparison.Ordinal);
        if (at < 0) return null;
        var rest = line[(at + marker.Length)..];
        var end = rest.IndexOf(' ');
        return end < 0 ? rest : rest[..end];
    }

    private static bool IsWordEnd(string line, int index) => index >= line.Length || !char.IsDigit(line[index]);
}

/// <summary>Whether the game's window has the keyboard focus: a recovery never restarts the game under the player's hands.</summary>
internal static partial class GameWindowFocus
{
    public static bool IsForeground(int processId)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var window = GetForegroundWindow();
        return window != IntPtr.Zero && GetWindowThreadProcessId(window, out var owner) != 0 && owner == processId;
    }

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr window, out int processId);
}
