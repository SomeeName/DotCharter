namespace DotCharter.UI.Editing.Tracks;

/// <summary>
///     The ghost an empty spot on a timeline event row shows under the pointer: what a click there
///     would add, drawn on THAT row. It rides on the selection's preview event points, so the
///     renderer's per-panel preview routing and its glyph registration cover it unchanged: an
///     <see cref="EventPoint" /> whose <see cref="EventPoint.Events" /> names the row and whose
///     <see cref="EventPoint.Section" /> holds the localized label.
///     <para>
///         The old preview named its row through the label ("+ Add Tone", else "+ Add Event"), so
///         a hovered PHRASES row drew its ghost on the SECTIONS row (nowhere, once that row auto-hid),
///         and the lyrics and showlights rows had none at all.
///     </para>
/// </summary>
public static class RowHoverGhost
{
    private const string Prefix = "dotcharter:hover-ghost:";

    private static readonly EventRow[] Rows =
        [EventRow.Tone, EventRow.Section, EventRow.Phrase, EventRow.Lyric, EventRow.Showlight];

    private static readonly string[] Tags = [.. Rows.Select(r => Prefix + r)];

    /// <summary>The ghost for <paramref name="row" /> at <paramref name="at" />.</summary>
    public static EventPoint Create(EventRow row, FractionalPosition at, string label) =>
        new() { Position = at, Section = label, Events = Tags[Array.IndexOf(Rows, row)] };

    /// <summary>The row a preview's <see cref="EventPoint.Events" /> names, or <see cref="EventRow.None" />
    ///     for a preview that is not a ghost (a dragged marker). No allocation: it runs per frame.</summary>
    public static EventRow RowOf(string? events)
    {
        if (events == null || !events.StartsWith(Prefix, StringComparison.Ordinal)) return EventRow.None;
        for (var i = 0; i < Tags.Length; i++)
        {
            if (string.Equals(Tags[i], events, StringComparison.Ordinal)) return Rows[i];
        }

        return EventRow.None;
    }

    /// <summary>The label's resource key, or null for a row a click on an empty spot adds nothing to
    ///     (LINKS groups are made from a selection; the MEASURES band only edits existing beats).</summary>
    public static string? LabelKey(EventRow row) => row switch
    {
        EventRow.Tone => "Timeline_HoverGhost_Tone",
        EventRow.Section => "Timeline_HoverGhost_Section",
        EventRow.Phrase => "Timeline_HoverGhost_Phrase",
        EventRow.Lyric => "Timeline_HoverGhost_Lyric",
        EventRow.Showlight => "Timeline_HoverGhost_Showlight",
        _ => null
    };
}
