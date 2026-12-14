namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The hashes of project parts (<see cref="ChartProjectPartsFootprint" />) as the project is now, kept for one project
///     revision: twenty held proposals that name the same part read it once, and a second pass at the same revision reads
///     nothing. A different project or revision drops the lot.
/// </summary>
public sealed class ChartPartHashes
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, string?> _hashes = new(StringComparer.Ordinal);
    private ChartProject? _project;
    private long _revision;

    private readonly Dictionary<Arrangement, (long Revision, string Digest)> _arrangements = new(ReferenceEqualityComparer.Instance);

    /// <summary>How many whole arrangements were scanned (every note serialized) since the cache was made; for tests.</summary>
    public int ArrangementScans { get; private set; }

    /// <summary>How many parts were read (hashed from the project) since the cache was made; for tests.</summary>
    public int Reads { get; private set; }

    /// <summary>The hash of <paramref name="name" />, read with <paramref name="read" /> unless this revision already has it.</summary>
    public string? Of(ChartProject project, string name, Func<ChartProject, string, string?> read)
    {
        lock (_gate)
        {
            var revision = project.GetRevision();
            if (!ReferenceEquals(_project, project) || _revision != revision)
            {
                _hashes.Clear();
                _project = project;
                _revision = revision;
            }

            if (_hashes.TryGetValue(name, out var known)) return known;
            Reads++;
            return _hashes[name] = read(project, name);
        }
    }

    /// <summary>
    ///     The digest of <paramref name="arrangement" />, made with <paramref name="scan" /> only when the arrangement's own
    ///     revision moved since the last digest, so an edit elsewhere in the project costs no note scan at all.
    /// </summary>
    public string DigestOf(Arrangement arrangement, Func<Arrangement, string> scan)
    {
        lock (_gate)
        {
            var revision = arrangement.GetRevision();
            if (_arrangements.TryGetValue(arrangement, out var known) && known.Revision == revision) return known.Digest;
            ArrangementScans++;
            var digest = scan(arrangement);
            _arrangements[arrangement] = (revision, digest);
            return digest;
        }
    }
}
