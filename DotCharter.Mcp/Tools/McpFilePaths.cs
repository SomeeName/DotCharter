using DotCharter.Services.Infrastructure.Storage;
using DotCharter.Services.Session.CoverArt;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The paths the File-menu tools take from a client: a file to read is one that already exists (relative paths are read
///     from the project folder), a cover is an image inside the project folder, and anything written goes into the project's own
///     <c>export/</c> folder and nowhere else.
/// </summary>
internal static class McpFilePaths
{
    /// <summary>The full path of an existing local file; a relative path is resolved against the project folder.</summary>
    public static string ExistingFile(string projectPath, string path)
    {
        var full = Resolve(projectPath, path);
        return File.Exists(full) ? full : throw new McpToolException($"\"{path}\" is not an existing file");
    }

    /// <summary>The cover's path relative to the project folder, or empty to clear it; refused outside the folder.</summary>
    public static string ProjectCover(string projectPath, string cover)
    {
        if (cover.Length == 0) return "";
        var folder = ProjectFolder(projectPath);
        var full = Resolve(projectPath, cover);
        if (!IsInside(folder, full)) throw new McpToolException("the cover must be an image inside the project folder");
        if (!CoverImages.IsImageFile(full) || !File.Exists(full))
            throw new McpToolException($"\"{cover}\" is not an existing PNG, JPEG, WebP, BMP or GIF file");
        return Path.GetRelativePath(folder, full);
    }

    /// <summary>The project's <c>export/</c> folder, created if missing; refused when the project has no file yet.</summary>
    public static string ExportFolder(string projectPath)
    {
        var folder = Path.Combine(ProjectFolder(projectPath), ProjectFolderLayout.ExportFolderName);
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>A file name safe to write into the export folder, from the song's or arrangement's name.</summary>
    public static string ExportFile(string projectPath, string baseName, string extension)
    {
        var folder = ExportFolder(projectPath);
        var name = SafeFileName.Make(baseName);
        var full = Path.GetFullPath(Path.Combine(folder, (name.Length == 0 ? "chart" : name) + extension));
        return IsInside(folder, full) ? full : throw new McpToolException("the export file would land outside the project's export folder");
    }

    private static string ProjectFolder(string projectPath) => string.IsNullOrWhiteSpace(projectPath)
        ? throw new McpToolException("the project has no file yet, so it has no folder; the charter saves it first")
        : ProjectFolderLayout.ProjectDirectory(projectPath);

    private static string Resolve(string projectPath, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new McpToolException("the path is empty");
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
            throw new McpToolException("network paths are not read");
        return Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(ProjectFolder(projectPath), path));
    }

    private static bool IsInside(string folder, string full)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }
}
