namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The strict shape check of a request: a field of another kind set, or one the kind needs
///     missing, rejects it (never repaired), and so does a request over <see cref="ChartProposalHost.MaxChanges" />.
/// </summary>
public static class ChartProposalShape
{
    /// <summary>Null when the request has exactly its kind's fields; else why not.</summary>
    public static ChartProposalRejection? Check(ChartProposalRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ok = request.Kind switch
        {
            ChartProposalKind.Anchors => IsAnchors(request),
            ChartProposalKind.Fingering => IsChords(request, fingers: true),
            ChartProposalKind.ChordNames => IsChords(request, fingers: false),
            ChartProposalKind.Structure => IsStructure(request),
            ChartProposalKind.Operations => IsOperations(request),
            _ => request.Kind.IsTone() && IsTone(request)
        };
        ok = ok && request.Tone is not null == request.Kind.IsTone() &&
             request.Operations is not null == (request.Kind == ChartProposalKind.Operations);
        if (!ok)
        {
            return new ChartProposalRejection(ChartProposalRejectionCodes.Malformed,
                $"a {request.Kind} proposal sets a field of another kind or leaves out one it needs");
        }

        var size = (request.Anchors?.Count ?? 0) + (request.Notes?.Count ?? 0) + (request.Chords?.Count ?? 0) +
                   (request.Structure?.Count ?? 0) + (request.Operations?.Count ?? 0) + (request.Tone?.Gear?.Sum(g => 1 + (g.Knobs?.Count ?? 0)) ?? 0);
        return size > ChartProposalHost.MaxChanges
            ? new ChartProposalRejection(ChartProposalRejectionCodes.TooLarge,
                $"{size} changes; one proposal may carry at most {ChartProposalHost.MaxChanges}")
            : null;
    }

    private static bool IsTone(ChartProposalRequest r)
    {
        if (r is not { Start: null, End: null, Anchors: null, Notes: null, Chords: null, Structure: null, Tone: { } tone }) return false;
        var bare = tone is { Name: null, VolumeDb: null, Descriptors: null, Gear: null, Import: null };
        return r.Kind switch
        {
            ChartProposalKind.ToneCreate => tone.Import is not null ? IsImportedTone(tone) : IsNewTone(tone),
            ChartProposalKind.ToneEdit => !bare && tone is { Revision: not null, NewKey: null, Assignment: null },
            ChartProposalKind.ToneRename => bare && tone is { Revision: not null, NewKey: not null, Assignment: null },
            ChartProposalKind.ToneDelete => bare && tone is { Revision: not null, NewKey: null, Assignment: null },
            _ => bare && tone is { Revision: null, NewKey: null, Assignment: not null }
        };
    }

    private static bool IsImportedTone(ToneProposalRequest tone) =>
        tone is { Name: null, VolumeDb: null, Descriptors: null, Gear: null, Revision: null, NewKey: null, Assignment: null };

    private static bool IsNewTone(ToneProposalRequest tone) => tone.Name is not null && tone.VolumeDb is not null &&
        tone is { Revision: null, NewKey: null, Assignment: null, Descriptors: not null, Gear: not null };

    private static bool IsAnchors(ChartProposalRequest r) =>
        r is { Start: not null, Anchors: not null, Notes: not null, Chords: not null, Structure: null } &&
        r.Chords.All(c => c is { Fingers: null, Name: null } && c.Frets is not null);

    private static bool IsChords(ChartProposalRequest r, bool fingers) =>
        r is { Start: null, End: null, Anchors: null, Notes: null, Structure: null, Chords.Count: > 0 } &&
        r.Chords.All(c => c.Frets is not null && (fingers
            ? c is { Fingers: not null, Name: null }
            : c is { Fingers: null, Name: not null }));

    private static bool IsOperations(ChartProposalRequest r) =>
        r is { ArrangementIndex: -1, ArrangementName: "", LevelIndex: 0, Operations.Count: > 0 } &&
        r is { Start: null, End: null, Anchors: null, Notes: null, Chords: null, Structure: null } &&
        r.Operations.All(step => step is not null);

    private static bool IsStructure(ChartProposalRequest r) =>
        r is { Start: null, End: null, Anchors: null, Notes: null, Chords: null, Structure.Count: > 0 };
}
