using System.Collections.ObjectModel;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Showlights;

/// <summary>
///     The pure core of dragging showlights along the SHOWLIGHTS row. The cues move rigidly by one
///     grid-snapped delta; nothing in the project changes until the drop, which is ONE undo step
///     (<see cref="ShowlightEdits" />), so a cancel has nothing to put back and the list the 3D preview
///     reads stays in time order the whole time.
///     <para>
///         A drop never goes before position zero (the delta is clamped for the whole set) and never
///         lands a cue on a position where another cue of the SAME lane stays (refused: the preview keeps
///         the last legal delta), because a position holds one cue per lane.
///     </para>
/// </summary>
public sealed class ShowlightDrag
{
    private readonly IReadOnlyList<Showlight> _all;
    private readonly List<Showlight> _moving;

    /// <param name="all">Every showlight of the song.</param>
    /// <param name="moving">The cues the drag carries; ones not in <paramref name="all" /> are ignored.</param>
    public ShowlightDrag(IReadOnlyList<Showlight> all, IEnumerable<Showlight> moving)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(moving);
        _all = all;
        _moving = moving.Distinct().Where(all.Contains).ToList();
    }

    /// <summary>The delta the drop would apply now (zero until a legal move was previewed).</summary>
    public FractionalPosition Applied { get; private set; } = FractionalPosition.Zero;

    /// <summary>How many cues the drag carries.</summary>
    public int Count => _moving.Count;

    /// <summary>True when <paramref name="light" /> moves with this drag.</summary>
    public bool Carries(Showlight light)
    {
        foreach (var moving in _moving)
        {
            if (ReferenceEquals(moving, light)) return true;
        }

        return false;
    }

    /// <summary>Asks for <paramref name="requestedDelta" />: clamped at zero, refused when it would stack two cues of one lane.</summary>
    public FractionalPosition Preview(FractionalPosition requestedDelta)
    {
        if (_moving.Count == 0) return Applied;
        var earliest = _moving.Min(m => m.Position);
        var delta = earliest + requestedDelta < FractionalPosition.Zero ? FractionalPosition.Zero - earliest : requestedDelta;
        if (IsLegal(delta)) Applied = delta;
        return Applied;
    }

    /// <summary>True when no carried cue, shifted by <paramref name="delta" />, meets a staying cue of its lane.</summary>
    public bool IsLegal(FractionalPosition delta)
    {
        if (delta == FractionalPosition.Zero) return true;
        foreach (var light in _moving)
        {
            var to = light.Position + delta;
            if (to < FractionalPosition.Zero) return false;
            var lane = ShowlightEdits.LaneOf(light);
            foreach (var other in _all)
            {
                if (other.Position == to && !Carries(other) && ShowlightEdits.LaneOf(other) == lane) return false;
            }
        }

        return true;
    }

    /// <summary>The drop as one undo step, or null when it moves nothing.</summary>
    public IChartAction? Commit(ObservableCollection<Showlight> collection, Action? redraw)
    {
        ArgumentNullException.ThrowIfNull(collection);
        if (Applied == FractionalPosition.Zero || _moving.Count == 0) return null;
        var delta = Applied;
        var after = _moving.Select(s => new Showlight { Position = s.Position + delta, Type = s.Type, Note = s.Note });
        return ShowlightEdits.Mutate(collection, _moving, after, redraw);
    }
}
