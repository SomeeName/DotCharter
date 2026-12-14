using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotCharter.Tests.Infrastructure;

/// <summary>One partial type: its project, full name, the files that declare it and whether a generator needs it partial.</summary>
internal sealed record PartialType(string Project, string Name, string[] Files, bool GeneratorNeedsIt)
{
    public string Key => $"{Project}/{Name}";
}

/// <summary>
///     Which product files belong to the same type (#1754). Every size lint measures a UNIT: a file on its own, or
///     every file of a type that is split over partial files, summed. Moving code into a new partial file therefore
///     never lowers a type's measured size. Built from a Roslyn parse of each file (<see cref="RepoSnapshot.Tree" />),
///     so a partial named unlike its type still joins it. Files that share any split type form one unit, named by
///     its root file (<c>Foo.cs</c> or <c>Foo.axaml.cs</c> before <c>Foo.Bar.cs</c>).
/// </summary>
internal static class PartialTypeIndex
{
    /// <summary>The generator needs that justify a partial type, named in every lint message about new partials.</summary>
    public const string GeneratorReasons =
        "XAML code-behind (a .axaml twin), [GeneratedRegex], [LibraryImport], CommunityToolkit [ObservableProperty] or " +
        "[RelayCommand], or a source-generated JSON context ([JsonSerializable])";

    private static readonly HashSet<string> GeneratorAttributes = new(StringComparer.Ordinal)
    {
        "GeneratedRegex", "LibraryImport", "ObservableProperty", "RelayCommand", "JsonSerializable",
    };

    private static readonly Lazy<IReadOnlyList<PartialType>> ProductTypeList =
        new(static () => Build(ProductCsFiles().Select(p => (p, RepoSnapshot.Text(p) ?? ""))));

    private static readonly Lazy<Dictionary<string, string[]>> ProductUnitList = new(static () => Units(ProductTypes));

    /// <summary>Every partial type in the product projects and the JuceSharp C# sources.</summary>
    public static IReadOnlyList<PartialType> ProductTypes => ProductTypeList.Value;

    /// <summary>The files measured together with <paramref name="relative" /> (itself included), sorted.</summary>
    public static string[] UnitFiles(string relative) =>
        ProductUnitList.Value.TryGetValue(relative, out var files) ? files : [relative];

    /// <summary>The path a unit is measured and pinned under: its root file (fewest dots, then shortest name).</summary>
    public static string UnitName(string relative) => UnitName(UnitFiles(relative));

    public static string UnitName(IEnumerable<string> files) =>
        files.Select(f => (File: f, Name: Path.GetFileName(f).Replace(".axaml.cs", ".cs", StringComparison.Ordinal)))
            .OrderBy(x => x.Name.Count(c => c == '.'))
            .ThenBy(x => x.Name.Length)
            .ThenBy(x => x.File, StringComparer.Ordinal)
            .First().File;

    /// <summary>The product C# files: every <c>DotCharter.*</c> project but the tests, and <c>JuceSharp/src/*</c>.</summary>
    public static IEnumerable<string> ProductCsFiles()
    {
        var root = RepoSnapshot.Root;
        var projects = Directory.EnumerateDirectories(root, "DotCharter.*")
            .Where(p => Path.GetFileName(p) != "DotCharter.Tests")
            .ToList();
        var juceSharp = Path.Combine(root, "JuceSharp", "src");
        if (Directory.Exists(juceSharp)) projects.AddRange(Directory.EnumerateDirectories(juceSharp));

        return projects
            .SelectMany(p => RepoSnapshot.EnumerateFiles(p, "*.cs", SearchOption.AllDirectories))
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(f => !f.Contains("/bin/", StringComparison.Ordinal) && !f.Contains("/obj/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);
    }

    /// <summary>The partial types declared by these sources. Pure, so the probes can feed it planted files.</summary>
    public static IReadOnlyList<PartialType> Build(IEnumerable<(string Path, string Source)> files)
    {
        var found = new Dictionary<(string Project, string Name), (SortedSet<string> Files, bool Generator)>();
        foreach (var (path, source) in files)
        {
            var xamlCodeBehind = path.EndsWith(".axaml.cs", StringComparison.Ordinal);
            var root = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview)).GetRoot();
            foreach (var type in root.DescendantNodes().OfType<TypeDeclarationSyntax>().Where(t => t.Modifiers.Any(SyntaxKind.PartialKeyword)))
            {
                var key = (ProjectOf(path), FullName(type));
                if (!found.TryGetValue(key, out var entry)) entry = (new SortedSet<string>(StringComparer.Ordinal), false);
                entry.Files.Add(path);
                found[key] = (entry.Files, entry.Generator || xamlCodeBehind || UsesAGenerator(type));
            }
        }

        return
        [
            .. found
                .Select(kv => new PartialType(kv.Key.Project, kv.Key.Name, [.. kv.Value.Files], kv.Value.Generator))
                .OrderBy(t => t.Key, StringComparer.Ordinal),
        ];
    }

    /// <summary>Each file of a split type mapped to every file it is measured with (files sharing any split type join).</summary>
    public static Dictionary<string, string[]> Units(IEnumerable<PartialType> types)
    {
        var parent = new Dictionary<string, string>(StringComparer.Ordinal);

        string Find(string file)
        {
            while (parent[file] != file) file = parent[file] = parent[parent[file]];
            return file;
        }

        foreach (var type in types.Where(t => t.Files.Length > 1))
        {
            foreach (var file in type.Files) parent.TryAdd(file, file);
            foreach (var file in type.Files.Skip(1)) parent[Find(file)] = Find(type.Files[0]);
        }

        var groups = parent.Keys.GroupBy(Find, StringComparer.Ordinal)
            .Select(g => g.Order(StringComparer.Ordinal).ToArray())
            .ToArray();
        return groups.SelectMany(g => g.Select(file => (file, g))).ToDictionary(x => x.file, x => x.g, StringComparer.Ordinal);
    }

    private static bool UsesAGenerator(TypeDeclarationSyntax type) =>
        type.DescendantNodesAndSelf().OfType<AttributeSyntax>().Any(a => GeneratorAttributes.Contains(SimpleName(a.Name)));

    private static string SimpleName(NameSyntax name)
    {
        var text = name switch
        {
            QualifiedNameSyntax q => q.Right.Identifier.Text,
            AliasQualifiedNameSyntax a => a.Name.Identifier.Text,
            SimpleNameSyntax s => s.Identifier.Text,
            _ => name.ToString(),
        };
        return text.EndsWith("Attribute", StringComparison.Ordinal) ? text[..^"Attribute".Length] : text;
    }

    private static string ProjectOf(string path)
    {
        var parts = path.Split('/');
        return parts.Length > 3 && parts[0] == "JuceSharp" ? string.Join('/', parts[..3]) : parts[0];
    }

    private static string FullName(TypeDeclarationSyntax type)
    {
        var parts = new List<string>();
        for (SyntaxNode? node = type; node != null; node = node.Parent)
        {
            switch (node)
            {
                case TypeDeclarationSyntax t:
                    parts.Add(t.Identifier.Text + (t.TypeParameterList is { } tp ? $"`{tp.Parameters.Count}" : ""));
                    break;
                case BaseNamespaceDeclarationSyntax ns:
                    parts.Add(ns.Name.ToString());
                    break;
            }
        }

        parts.Reverse();
        return string.Join('.', parts);
    }
}
