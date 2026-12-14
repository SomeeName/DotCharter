// Neural-amp (namamp) capture status: the bounded async poll that lets the status badge catch an asynchronous capture load. Split out of PedalboardViewModel.

using DotCharter.Tone.Audio.Dsp;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Tone.UI.ViewModels.PlayMode;

/// <summary>
///     <c>SetNodeString(namamp, modelPath, …)</c> returns TRUE immediately and the
///     native capture load finishes a few hundred ms later, so a status read taken
///     right after the push ALWAYS sees loaded=0. With only the Sync-time read the
///     card sat on its "no model loaded" warning for the rest of the session even
///     though the amp was live — the badge lied. This is a SELF-TERMINATING burst
///     (it cannot exist while idle, unlike a standing timer): it stops the moment
///     every neural amp reports loaded, or after the budget below.
/// </summary>
/// <param name="dispatcher">The UI thread; null makes the poll inert (unit tests
/// drive the refresh directly).</param>
/// <param name="chain">The chain the board is pointed at, read per poll (a seat
/// switch repoints it).</param>
/// <param name="refresh">Re-reads every card's badge, on the UI thread.</param>
internal sealed class RigNeuralAmpStatusPoll(IUiDispatcher? dispatcher, Func<IDspChainService> chain, Action refresh)
{
    /// <summary>The native neural-amp module id (mirrors
    /// <see cref="PedalNodeViewModel.IsNeuralAmp"/>'s key).</summary>
    private const string NamampModuleTypeId = "namamp";

    private int _pending;

    /// <summary>Poll cadence / budget (test seams — the real board polls ~250 ms
    /// for ~3 s, which comfortably covers a NAM/AIDA-X load).</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMilliseconds(250);

    public int Attempts { get; set; } = 12;

    /// <summary>The in-flight status poll (null when idle) — a test seam so the
    /// bounded burst can be awaited deterministically.</summary>
    public Task? Current { get; private set; }

    /// <summary>Arms a bounded re-read of the neural-amp status badges after a
    /// capture was bound to a namamp node (the native load is ASYNCHRONOUS). Inert
    /// without a UI dispatcher; at most one burst runs at a time.</summary>
    public void Schedule()
    {
        if (dispatcher == null) return;
        if (System.Threading.Interlocked.Exchange(ref _pending, 1) == 1) return;

        Current = Task.Run(async () =>
        {
            try
            {
                for (var i = 0; i < Attempts; i++)
                {
                    await Task.Delay(Interval).ConfigureAwait(false);
                    dispatcher.Post(refresh);
                    if (AllNeuralAmpsLoaded(chain())) break;
                }
            }
            catch
            {
                // The badge is cosmetic — a failed poll must never break the rig.
            }
            finally
            {
                System.Threading.Volatile.Write(ref _pending, 0);
            }
        });
    }

    /// <summary>True when every neural amp in the chain reports a loaded capture
    /// (also true when the chain carries none) — the poll's stop condition. Read off
    /// the UI thread: <see cref="IDspChainService"/> is lock-guarded and throw-free.</summary>
    internal static bool AllNeuralAmpsLoaded(IDspChainService dsp)
    {
        foreach (var node in dsp.GetNodes())
        {
            if (!string.Equals(node.ModuleTypeId, NamampModuleTypeId, StringComparison.Ordinal)) continue;
            if (dsp.GetParam(node.NodeId, "loaded") is not 1f) return false;
        }

        return true;
    }
}
