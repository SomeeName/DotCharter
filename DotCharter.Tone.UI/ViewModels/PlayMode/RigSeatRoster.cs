// Which PLAYER's rig this one surface can edit (per-seat rigs, ABI v28+): the seat list and the rule for replacing it. Split out of PedalboardViewModel.

using System.Collections.ObjectModel;

namespace DotCharter.Tone.UI.ViewModels.PlayMode;

/// <summary>One entry in the rig's seat picker: the engine seat and what to call
/// it. The label is whatever the publisher supplied.</summary>
public sealed record RigSeatOption(int Player, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
///     The seats a rig can be pointed at.
///
///     <para>
///         Exactly ONE by default, which is the whole single-player story: the
///         picker is hidden, the selected seat is seat 0, and nothing about the rig
///         changed. A publisher replaces the list through <see cref="Replace" />; no
///         product code publishes more than one seat (there is no couch co-op).
///     </para>
/// </summary>
internal sealed class RigSeatRoster
{
    public ObservableCollection<RigSeatOption> Seats { get; } =
        [new RigSeatOption(0, "Player 1")];

    /// <summary>
    ///     Whether to offer the picker at all. One seat is not a choice, and a
    ///     dropdown over it is a live-looking control over nothing — the same rule
    ///     that keeps a capability the app cannot honour off the screen.
    /// </summary>
    public bool HasMultipleSeats => Seats.Count > 1;

    /// <summary>
    ///     Replaces the seat list and returns the seat to select: the one for
    ///     <paramref name="keepPlayer" /> when it survives — a name change must not
    ///     yank the rig out from under whoever is dialling it in — else the first.
    ///     <para>
    ///         Seats the ENGINE cannot host (outside 0..<paramref name="ceiling" />)
    ///         are dropped rather than offered: <c>IPlayerDspChains.For</c> clamps
    ///         out-of-range indices into range, so a seat past the ceiling would
    ///         silently edit somebody else's rig. An empty result collapses back to
    ///         the single-player seat.
    ///     </para>
    /// </summary>
    public RigSeatOption Replace(IReadOnlyList<RigSeatOption>? seats, int ceiling, int keepPlayer)
    {
        var wanted = (seats ?? [])
            .Where(s => s.Player >= 0 && s.Player < ceiling)
            .OrderBy(s => s.Player)
            .ToList();

        if (wanted.Count == 0) wanted.Add(new RigSeatOption(0, "Player 1"));

        Seats.Clear();
        foreach (var seat in wanted) Seats.Add(seat);

        return Seats.FirstOrDefault(s => s.Player == keepPlayer) ?? Seats[0];
    }
}
