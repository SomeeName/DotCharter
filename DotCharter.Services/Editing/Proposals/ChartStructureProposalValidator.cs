using DotCharter.Services.Export.Rocksmith;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The structural check of a structure proposal: each change names the live marker it touches by
///     position AND name, lands on the beat grid (a section on a bar line), and uses a name Rocksmith
///     keeps. A bad change rejects the whole proposal; nothing is repaired.
/// </summary>
public static class ChartStructureProposalValidator
{
    /// <summary>The longest marker name a proposal may set.</summary>
    public const int MaxNameLength = 64;

    /// <summary>Checks every change; the changes with their names normalised, or why not.</summary>
    public static bool TryPlan(ChartProposalRequest request, Arrangement arrangement, IList<BeatMarker> beats,
        out List<ChartStructureChange>? changes, out ChartProposalRejection? rejection)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(beats);
        changes = null;
        rejection = null;
        var list = new List<ChartStructureChange>();
        var landed = new HashSet<(ChartStructureKind, FractionalPosition)>();
        foreach (var change in request.Structure!)
        {
            if (!TryChange(change, arrangement, beats, out var checkedChange, out rejection)) return false;
            if (checkedChange.To is { } to && !landed.Add((change.Kind, to)))
            {
                rejection = new(ChartProposalRejectionCodes.Conflict, $"two {Noun(change.Kind)}s land here", to);
                return false;
            }

            list.Add(checkedChange);
        }

        changes = list;
        return true;
    }

    private static bool TryChange(ChartStructureChange change, Arrangement arrangement, IList<BeatMarker> beats,
        out ChartStructureChange checkedChange, out ChartProposalRejection? rejection)
    {
        checkedChange = change;
        rejection = null;
        if (!HasFieldsOf(change))
        {
            rejection = new(ChartProposalRejectionCodes.Malformed,
                $"a {change.Op.ToString().ToLowerInvariant()} sets the wrong fields", change.From ?? change.To);
            return false;
        }

        if (change.From is { } from && !arrangement.EventPoints.Any(e =>
                e.Position == from && string.Equals(NameOf(e, change.Kind).Trim(), change.OldName, StringComparison.Ordinal)))
        {
            rejection = new(ChartProposalRejectionCodes.UnknownMarker,
                $"there is no {Noun(change.Kind)} \"{change.OldName}\" here", from);
            return false;
        }

        if (change.To is { } to && !OnGrid(to, change.Kind, beats))
        {
            rejection = new(ChartProposalRejectionCodes.OffGrid, change.Kind == ChartStructureKind.Section
                ? "a section starts on a bar line"
                : "a phrase starts on a beat", to);
            return false;
        }

        if (change.Name is null) return true;
        if (!TryName(change.Kind, change.Name, out var name))
        {
            rejection = new(change.Kind == ChartStructureKind.Section
                    ? ChartProposalRejectionCodes.SectionName
                    : ChartProposalRejectionCodes.PhraseName,
                change.Kind == ChartStructureKind.Section
                    ? $"\"{change.Name}\" is not a Rocksmith section name"
                    : $"\"{change.Name}\" is not a phrase name Rocksmith keeps (letters A-Z, digits, spaces, _ and # only)",
                change.At);
            return false;
        }

        checkedChange = change with { Name = name };
        return true;
    }

    /// <summary>Each operation sets exactly its own fields.</summary>
    private static bool HasFieldsOf(ChartStructureChange c) => c.Op switch
    {
        ChartStructureOp.Add => c is { From: null, OldName: null, To: not null, Name: not null },
        ChartStructureOp.Rename => c is { From: not null, OldName: not null, To: null, Name: not null },
        ChartStructureOp.Move => c is { From: not null, OldName: not null, To: not null, Name: null },
        ChartStructureOp.Remove => c is { From: not null, OldName: not null, To: null, Name: null },
        _ => false
    } && c.Anchors.Count == 0;

    private static bool OnGrid(FractionalPosition position, ChartStructureKind kind, IList<BeatMarker> beats) =>
        position.Fraction == Fraction.Zero && position.BeatId >= 0 && position.BeatId < beats.Count &&
        (kind == ChartStructureKind.Phrase || beats[position.BeatId].IsMeasure);

    private static bool TryName(ChartStructureKind kind, string name, out string? normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(name) || name.Length > MaxNameLength || name.Any(char.IsControl)) return false;
        if (kind == ChartStructureKind.Section)
        {
            normalized = RsSectionCatalog.Normalize(name);
            return normalized is not null;
        }

        var trimmed = name.Trim();
        if (!RsPhraseName.IsLegal(trimmed)) return false;
        normalized = trimmed;
        return true;
    }

    private static string NameOf(EventPoint e, ChartStructureKind kind) =>
        (kind == ChartStructureKind.Section ? e.Section : e.Phrase) ?? "";

    private static string Noun(ChartStructureKind kind) => kind == ChartStructureKind.Section ? "section" : "phrase";
}
