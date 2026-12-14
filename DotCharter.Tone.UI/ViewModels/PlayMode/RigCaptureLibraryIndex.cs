// The local capture library as the rig reads it: path → manifest for the neural-amp faceplate, and the pickable files for a card's file strip. Split out of PedalboardViewModel.

using DotCharter.Tone.Online.Tone3000;

namespace DotCharter.Tone.UI.ViewModels.PlayMode;

/// <summary>One local-library capture as a pickable row on a card's file strip
/// (and the dock's file column): the manifest title — fallback: the bare file
/// name — over the absolute path <see cref="PedalStringParamViewModel.LoadFile"/>
/// pushes.</summary>
public sealed record NamCaptureChoice(string Title, string FilePath);

/// <summary>
///     Capture path → its library manifest, materialized ONCE per board sync and
///     dropped at the next one (<see cref="Invalidate" />). A neural amp's
///     faceplate asks per card, and <see cref="INamCaptureLibrary.GetAll"/> is a
///     directory scan plus one JSON read per capture — cheap once, wasteful per
///     card.
/// </summary>
internal sealed class RigCaptureLibraryIndex(INamCaptureLibrary library)
{
    /// <summary>Null = not built yet for this rebuild; empty = built and the
    /// library is empty/absent (so it is never rebuilt in a loop).</summary>
    private Dictionary<string, NamCaptureManifest>? _index;

    /// <summary>A resync re-reads the library (a capture may have been downloaded).</summary>
    public void Invalidate() => _index = null;

    /// <summary>Resolves a capture file path to its local-library manifest so the
    /// neural amp head can print the capture's real NAME and AUTHOR on its
    /// faceplate instead of a file name. Null whenever we cannot prove it: no
    /// library wired (unit tests, preset-only hosts), a capture picked from an
    /// arbitrary folder, or an unreadable library — the faceplate then falls back
    /// to the de-slugged file name, which is still a name and never a path.</summary>
    public NamCaptureManifest? Lookup(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        return Ensure().TryGetValue(path, out var manifest) ? manifest : null;
    }

    /// <summary>Builds (once per sync) the path→manifest index the faceplate
    /// lookup and the library picker share. Throw-free: a broken library yields
    /// an empty index, never a broken board.</summary>
    private Dictionary<string, NamCaptureManifest> Ensure()
    {
        if (_index != null) return _index;

        var index = new Dictionary<string, NamCaptureManifest>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var entry in library.GetAll())
                index[entry.FilePath] = entry.Manifest;
        }
        catch
        {
            // A broken library is a missing byline, never a broken board.
        }

        return _index = index;
    }

    /// <summary>
    ///     The local library's files that fit a file param's wildcard filter
    ///     ("*.nam;*.aidax" offers the NAM/AIDA-X captures, a cab's "*.wav"
    ///     offers only the downloaded IRs), titled from the manifest (fallback:
    ///     the bare file name) and ordered by title. Empty when no library is
    ///     wired or nothing fits — the card strip's picker then hides.
    /// </summary>
    public IReadOnlyList<NamCaptureChoice> ListChoices(string fileFilter)
    {
        var accepted = RigDockUnit.ExtensionsFrom(fileFilter);
        if (accepted.Count == 0) return [];

        var choices = new List<NamCaptureChoice>();
        foreach (var (path, manifest) in Ensure())
        {
            if (!accepted.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                continue;
            var title = manifest.Title is { Length: > 0 } t
                ? t
                : System.IO.Path.GetFileNameWithoutExtension(path);
            choices.Add(new NamCaptureChoice(title, path));
        }

        choices.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase));
        return choices;
    }
}
