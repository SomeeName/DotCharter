using System.Xml;
using DotCharter.Services.Parsing.Rscp;

namespace DotCharter.Services.Export.Validation;

/// <summary>
///     The DLC keys the OTHER projects in this project's charts folder carry (each song has a folder of its own beside
///     this one). The game lists one song per key, and a project made by copying another song's project inherits its
///     key, so the export dialog warns when the key it will use is already stored there. Read once per instance (the
///     dialog makes one per open), on whichever thread asks first; only the header of each project file is read.
/// </summary>
public sealed class SiblingProjectKeys(string? projectPath)
{
    private readonly Lazy<IReadOnlyList<(string Folder, string Key)>> _keys =
        new(() => Scan(projectPath), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The folder names of the other projects whose stored key equals <paramref name="key" /> (ASCII letters and digits, any case).</summary>
    public IReadOnlyList<string> FoldersUsing(string key)
    {
        var wanted = Normalize(key);
        return wanted.Length == 0 ? [] : [.. _keys.Value.Where(k => k.Key.Equals(wanted, StringComparison.OrdinalIgnoreCase)).Select(k => k.Folder)];
    }

    private static string Normalize(string key) => new([.. key.Where(char.IsAsciiLetterOrDigit)]);

    private static List<(string Folder, string Key)> Scan(string? projectPath)
    {
        var found = new List<(string, string)>();
        if (string.IsNullOrWhiteSpace(projectPath)) return found;
        try
        {
            var own = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
            var charts = Path.GetDirectoryName(own);
            if (charts is null) return found;
            foreach (var folder in Directory.EnumerateDirectories(charts))
            {
                if (string.Equals(Path.GetFullPath(folder), own, StringComparison.OrdinalIgnoreCase)) continue;
                var file = ProjectFileIn(folder);
                if (file is null) continue;
                var key = Normalize(ReadKey(file));
                if (key.Length > 0) found.Add((Path.GetFileName(folder), key));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // An unreadable charts folder means no warning, never a failed check.
        }

        return found;
    }

    private static string? ProjectFileIn(string folder)
    {
        var standard = ProjectFiles.DefaultPath(folder);
        if (File.Exists(standard)) return standard;
        return Directory.EnumerateFiles(folder, ProjectFiles.Pattern).FirstOrDefault();
    }

    /// <summary>The header's <c>dcDlcKey</c>; the writer puts every header element before the audio and beat data, where the read stops.</summary>
    private static string ReadKey(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            if (!reader.ReadToFollowing("project")) return "";
            if (!reader.Read()) return "";
            while (!reader.EOF)
            {
                if (reader.NodeType != XmlNodeType.Element)
                {
                    if (!reader.Read()) break;
                    continue;
                }

                if (reader.Name == "dcDlcKey") return reader.ReadElementContentAsString().Trim();
                if (reader.Name is "musicFileName" or "stems" or "beats" or "arrangementFiles") return "";
                reader.Skip();
            }
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
        {
            // A half-written or locked neighbour is skipped.
        }

        return "";
    }
}
