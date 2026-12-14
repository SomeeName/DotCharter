namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Copies of the project at a few project revisions, so an AI app can ask what the charter changed after one of them
///     (<c>get_changes</c>). A copy is kept when a proposal is applied and when the app reads the project; only the newest
///     <see cref="MaxKept" /> stay. Thread-safe; <see cref="Record" /> reads the live project, so call it on the UI thread.
/// </summary>
public sealed class ChartRevisionKeeper
{
    /// <summary>How many copies are kept; the oldest goes first.</summary>
    public const int MaxKept = 8;

    private readonly object _gate = new();
    private readonly List<(string ProjectId, long Revision, ChartProject Copy)> _kept = [];

    /// <summary>Keeps a copy of <paramref name="project" /> at its current revision, unless one is kept already.</summary>
    public void Record(ChartProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var revision = project.GetRevision();
        lock (_gate)
        {
            if (_kept.Any(k => k.ProjectId == project.ProjectId && k.Revision == revision)) return;
        }

        var copy = ChartProjectCloner.Clone(project, retainIdentities: true);
        lock (_gate)
        {
            _kept.Add((project.ProjectId, revision, copy));
            if (_kept.Count > MaxKept) _kept.RemoveAt(0);
        }
    }

    /// <summary>The copy of project <paramref name="projectId" /> at <paramref name="revision" />, or null when none is kept.</summary>
    public ChartProject? At(string projectId, long revision)
    {
        lock (_gate) return _kept.FirstOrDefault(k => k.ProjectId == projectId && k.Revision == revision).Copy;
    }

    /// <summary>The revisions kept for project <paramref name="projectId" />, oldest first.</summary>
    public IReadOnlyList<long> Revisions(string projectId)
    {
        lock (_gate) return [.. _kept.Where(k => k.ProjectId == projectId).Select(k => k.Revision)];
    }
}
