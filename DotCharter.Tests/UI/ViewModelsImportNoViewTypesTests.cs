using System.Text.RegularExpressions;

namespace DotCharter.Tests.UI;

/// <summary>
///     #1684: a view model holds plain numbers and flags; the view converts them. No file under a
///     <c>ViewModels</c> folder may import <c>Avalonia.Controls</c> or any <c>*.Views</c> namespace.
///     There is no exception list.
/// </summary>
public sealed partial class ViewModelsImportNoViewTypesTests
{
    private static readonly string[] Roots = ["DotCharter.UI", "DotCharter.Tone.UI", "DotCharter.RigLab"];

    [GeneratedRegex(@"^\s*(global\s+)?using\s+(static\s+)?([A-Za-z_]\w*\s*=\s*)?(Avalonia\.Controls\b|[\w.]*\bViews\b)", RegexOptions.Multiline)]
    private static partial Regex ForbiddenUsing();

    [Fact]
    public void ViewModelFilesImportNoControlsOrViews()
    {
        var bad = ViewModelFiles()
            .Where(f => ForbiddenUsing().IsMatch(RepoSnapshot.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(TestPaths.RepoRoot(), f))
            .ToList();
        Assert.True(bad.Count == 0, "View models import Avalonia.Controls or a Views namespace:\n  " + string.Join("\n  ", bad));
    }

    [Fact]
    public void TheScanSeesTheViewModels() =>
        Assert.True(ViewModelFiles().Count() > 150, "the view-model walk found too few files; the roots moved");

    [Theory]
    [InlineData("using Avalonia.Controls;")]
    [InlineData("using DotCharter.UI.Views.Shell;")]
    [InlineData("global using Avalonia.Controls;")]
    [InlineData("using static Avalonia.Controls.Grid;")]
    public void TheRuleCatchesAnInsertedUsing(string line) => Assert.Matches(ForbiddenUsing(), line + "\nnamespace X;");

    [Theory]
    [InlineData("using Avalonia.Media;")]
    [InlineData("using DotCharter.UI.ViewModels.Shell;")]
    [InlineData("using DotCharter.Tone.UI.ViewModels.Shell;")]
    public void TheRuleLeavesOtherUsingsAlone(string line) => Assert.DoesNotMatch(ForbiddenUsing(), line + "\nnamespace X;");

    private static IEnumerable<string> ViewModelFiles()
    {
        var sep = Path.DirectorySeparatorChar;
        return Roots.Select(r => Path.Combine(TestPaths.RepoRoot(), r))
            .Where(Directory.Exists)
            .SelectMany(r => RepoSnapshot.EnumerateFiles(r, "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{sep}obj{sep}") && !f.Contains($"{sep}bin{sep}"))
            .Where(f => f.Contains($"{sep}ViewModels{sep}"));
    }
}
