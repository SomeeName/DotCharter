namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     Two ratchets on view-model growth in the UI projects (#1681). Both may only SHRINK.
///     <para>
///         <b>Folder:</b> <c>DotCharter.UI/ViewModels</c> may not gain files or lines. New view models go to
///         <c>DotCharter.Presentation</c>, written against interfaces such as <c>IEditorTransport</c>.
///     </para>
///     <para>
///         <b>Type:</b> every file of one type split over partial files (<see cref="PartialTypeIndex" />, #1754),
///         keyed by its shortest file name before the first dot, or a file on its own keyed the same way; its CODE LINES
///         (<see cref="CodeSize" />: no comments or blank lines, #1795) are summed and its files counted, so a new partial file never lowers the number. Only types at or above <see cref="FloorLines" /> are pinned. When a pin is too high the test
///         says so: lower it in the same change, never raise one.
///     </para>
/// </summary>
public sealed class UiViewModelGrowthRatchetTests
{
    // Code lines (#1795): the largest unpinned type measured 714 on 2026-12-13.
    private const int FloorLines = 720;

    private const string ViewModelFolder = "DotCharter.UI/ViewModels/";

    private const int FolderMaxFiles = 237;

    private const int FolderMaxLines = 34250;

    private static readonly string[] Projects = ["DotCharter.UI", "DotCharter.Tone.UI"];

    private sealed record Pin(int Files, int Lines);

    // Seeded 2026-12-13 (#1681), re-measured as code lines the same day (#1795).
    private static readonly Dictionary<string, Pin> Pins = new(StringComparer.Ordinal)
    {
        ["DotCharter.Tone.UI/PedalboardViewModel"] = new(4, 1704),
        ["DotCharter.UI/App"] = new(13, 1126),
        ["DotCharter.UI/ChartRenderer"] = new(3, 895),
        ["DotCharter.UI/GripInspectorViewModel"] = new(2, 921),
        ["DotCharter.UI/MainWindow"] = new(4, 758),
        ["DotCharter.UI/SheetMusicView"] = new(1, 873),
        ["DotCharter.UI/SongBrowserViewModel"] = new(1, 748),
        ["DotCharter.UI/TransportViewModel"] = new(1, 727),
    };

    [Fact]
    public void UiViewModelsFolderDoesNotGrow()
    {
        var files = RepoSnapshot.ProductSources.Where(p => p.StartsWith(ViewModelFolder, StringComparison.Ordinal)).ToArray();
        var lines = files.Sum(LineCount);
        var failures = new List<string>();

        if (files.Length > FolderMaxFiles)
            failures.Add($"{files.Length} files, pin {FolderMaxFiles}: a new view model goes to DotCharter.Presentation against interfaces (IEditorTransport), not here");
        else if (files.Length < FolderMaxFiles)
            failures.Add($"{files.Length} files against a pin of {FolderMaxFiles}: lower {nameof(FolderMaxFiles)}");

        if (lines > FolderMaxLines)
            failures.Add($"{lines:N0} lines, pin {FolderMaxLines:N0}: new view-model code goes to DotCharter.Presentation");
        else if (lines < FolderMaxLines)
            failures.Add($"{lines:N0} lines against a pin of {FolderMaxLines:N0}: lower {nameof(FolderMaxLines)}");

        Assert.True(failures.Count == 0, $"{ViewModelFolder}:\n" + string.Join('\n', failures));
    }

    [Fact]
    public void EachLargeUiTypeStaysWithinItsPin()
    {
        var failures = new List<string>();
        var measured = Measure();

        foreach (var (type, size) in measured.Where(m => m.Value.Lines >= FloorLines).OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            if (!Pins.TryGetValue(type, out var pin))
            {
                failures.Add($"{type}: {size.Lines:N0} lines in {size.Files} files reached the {FloorLines:N0}-line floor; extract a collaborator with its own job (never a partial file, never a helper that takes this type)");
                continue;
            }

            if (size.Lines > pin.Lines) failures.Add($"{type}: {size.Lines:N0} lines, pin {pin.Lines:N0}");
            else if (size.Lines < pin.Lines) failures.Add($"{type}: {size.Lines:N0} lines against a pin of {pin.Lines:N0}, lower the pin");

            if (size.Files > pin.Files) failures.Add($"{type}: {size.Files} files, pin {pin.Files}; no new partials");
            else if (size.Files < pin.Files) failures.Add($"{type}: {size.Files} files against a pin of {pin.Files}, lower the pin");
        }

        foreach (var type in Pins.Keys.Where(t => !measured.TryGetValue(t, out var size) || size.Lines < FloorLines))
            failures.Add($"{type}: below the {FloorLines:N0}-line floor or gone, delete its pin");

        Assert.True(failures.Count == 0, string.Join('\n', failures));
    }

    private static Dictionary<string, Pin> Measure()
    {
        var totals = new Dictionary<string, (int Files, int Lines)>(StringComparer.Ordinal);

        foreach (var path in RepoSnapshot.ProductSources)
        {
            var project = Projects.FirstOrDefault(p => path.StartsWith(p + "/", StringComparison.Ordinal));
            if (project is null) continue;

            var name = Path.GetFileName(PartialTypeIndex.UnitName(path));
            var key = $"{project}/{name[..name.IndexOf('.')]}";
            var (files, lines) = totals.GetValueOrDefault(key);
            totals[key] = (files + 1, lines + LineCount(path));
        }

        return totals.ToDictionary(t => t.Key, t => new Pin(t.Value.Files, t.Value.Lines), StringComparer.Ordinal);
    }

    private static int LineCount(string path) => CodeSize.FileLines(path);
}
