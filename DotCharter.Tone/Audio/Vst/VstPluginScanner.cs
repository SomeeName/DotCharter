namespace DotCharter.Tone.Audio.Vst;

/// <summary>Lists the VST3 plugins in the well-known install folders, by path and file name only.</summary>
internal static class VstPluginScanner
{
    public static List<VstPluginInfo> Scan(IAppLogger? logger)
    {
        // VST3 bundles live in well-known system directories on Windows. We
        // just walk those for *.vst3 entries (both directory bundles and
        // single-file modules). Loading each plugin to read its metadata is
        // expensive (and not all plugins survive a probe-load), so for now
        // we return the path + display name only and let the user pick.
        var roots = new List<string>();
        foreach (var env in new[] { "CommonProgramFiles", "ProgramFiles", "ProgramFiles(x86)" })
        {
            var p = Environment.GetEnvironmentVariable(env);
            if (!string.IsNullOrWhiteSpace(p))
            {
                var v = Path.Combine(p, "VST3");
                if (Directory.Exists(v)) roots.Add(v);
            }
        }
        var local = UserDataFolders.OtherProgramsLocalAppData;
        if (!string.IsNullOrEmpty(local))
        {
            var v = Path.Combine(local, "Programs", "Common", "VST3");
            if (Directory.Exists(v)) roots.Add(v);
        }

        var result = new List<VstPluginInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            try
            {
                // Directory-style bundles (the modern .vst3 layout) and the rare
                // single-file modules.
                foreach (var entry in Directory.EnumerateFileSystemEntries(root, "*.vst3", SearchOption.AllDirectories))
                {
                    if (!seen.Add(entry)) continue;
                    var name = Path.GetFileNameWithoutExtension(entry);
                    result.Add(new VstPluginInfo
                    {
                        Name = name,
                        PluginPath = entry,
                        Vendor = string.Empty,
                        IsEffect = true,
                    });
                }
            }
            catch (Exception ex)
            {
                logger?.Warning(AppLogCategory.Audio, $"VST3 scan skipped '{root}'", ex);
            }
        }
        result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return result;
    }
}
