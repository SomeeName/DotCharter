namespace DotCharter.Core.Domain.Project;

/// <summary>One stored copy of a tab file: the project keeps it so a re-import, <c>diff_tab</c> and <c>get_tab</c> do not need the original.</summary>
/// <param name="Number">1, 2, 3 ... within the tab; never reused.</param>
/// <param name="File">The file's place under the project's <c>.dotcharter/tabs</c> folder, with forward slashes.</param>
/// <param name="ImportedUtc">When the version was stored.</param>
/// <param name="Bytes">The stored file's size.</param>
/// <param name="AudioStripped">True when the embedded audio was left out because the file was large.</param>
public sealed record StoredTabVersion(int Number, string File, DateTime ImportedUtc, long Bytes, bool AudioStripped);

/// <summary>One source file the project keeps, with every version of it that was stored (oldest first).</summary>
public sealed class StoredTab
{
    /// <summary>Stable id; also the folder name under <c>.dotcharter/tabs</c>.</summary>
    public string Id { get; set; } = "";

    /// <summary>The path the file was imported from (the key a newer import of the same file matches by).</summary>
    public string SourcePath { get; set; } = "";

    public List<StoredTabVersion> Versions { get; set; } = [];

    public string FileName => Path.GetFileName(SourcePath);

    public StoredTabVersion? Newest => Versions.Count == 0 ? null : Versions.MaxBy(v => v.Number);

    public StoredTab Copy() => new() { Id = Id, SourcePath = SourcePath, Versions = [.. Versions.Select(v => v with { })] };
}

/// <summary>Where an arrangement's notes came from: a version of a stored tab and the track in it. The arrangement is named by its <see cref="Arrangement.Id" />, so a rename keeps the link.</summary>
public sealed record TabLink(string ArrangementId, string TabId, int Version, int TrackId, string TrackName);
