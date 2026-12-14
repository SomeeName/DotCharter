using System.Reflection;
using System.Text.RegularExpressions;

namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     A test class that calls <c>Environment.SetEnvironmentVariable</c> runs in a collection
///     that cannot overlap the parallel phase.
///     <para>
///         An environment variable is one value for the whole test process. A class that sets
///         one while 17 other classes build services that read it hands them its value
///         (<c>DOTCHARTER_HTDEMUCS_MODEL</c> did exactly that). Inject the value instead, or join
///         a <c>DisableParallelization</c> collection. The <c>NativeEngine</c> collection is the one
///         allowed exception: its members run one after another, and the variables they set
///         (the null-device switches) are read only by the native engine classes inside it.
///     </para>
/// </summary>
public sealed class EnvVarCollectionLintTests
{
    private static readonly Regex SetsEnvironment = new(@"Environment\s*\.\s*SetEnvironmentVariable\s*\(", RegexOptions.Compiled);
    private static readonly Regex RawString = new("\"\"\"[\\s\\S]*?\"\"\"", RegexOptions.Compiled);
    private static readonly Regex ClassDeclaration = new(@"\bclass\s+(?<n>[A-Za-z_]\w*)", RegexOptions.Compiled);

    /// <summary>Serial inside, and the variables set there belong to its own members.</summary>
    private static readonly string[] SerialInsideOnly = ["NativeEngine"];

    /// <summary>The decision: may this class set a process-wide variable?</summary>
    internal static bool MaySetEnvironment(Type t)
    {
        var name = t.GetCustomAttribute<CollectionAttribute>()?.Name;
        if (name == null) return false;
        if (SerialInsideOnly.Contains(name, StringComparer.Ordinal)) return true;
        var definition = t.Assembly.GetTypes()
            .FirstOrDefault(d => d.GetCustomAttribute<CollectionDefinitionAttribute>()?.Name == name);
        return definition?.GetCustomAttribute<CollectionDefinitionAttribute>()?.DisableParallelization == true;
    }

    [Fact]
    public void EveryTestClassThatSetsAnEnvironmentVariable_RunsSerialized()
    {
        var testRoot = Path.Combine(TestPaths.RepoRoot(), "DotCharter.Tests");
        var usingClasses = new HashSet<string>(StringComparer.Ordinal);
        var scanned = 0;
        foreach (var file in RepoSnapshot.EnumerateFiles(testRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") ||
                file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            {
                continue;
            }

            // This lint quotes the call it hunts for.
            if (Path.GetFileName(file) == "EnvVarCollectionLintTests.cs") continue;
            scanned++;
            // A raw string literal only quotes the call (ProductNullDeviceEnvLintTests).
            var code = RawString.Replace(SourceText.StripComments(RepoSnapshot.ReadAllText(file)), "");
            if (!SetsEnvironment.IsMatch(code)) continue;
            foreach (Match m in ClassDeclaration.Matches(code)) usingClasses.Add(m.Groups["n"].Value);
        }

        Assert.True(scanned > 500, $"only scanned {scanned} test files — the glob is broken.");

        var matched = typeof(EnvVarCollectionLintTests).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && usingClasses.Contains(t.Name) && HasTestCases(t))
            .ToList();
        Assert.True(matched.Count >= 6,
            $"only {matched.Count} test classes matched as environment-variable setters — the pattern stopped matching, so this lint passes vacuously.");

        var offenders = matched.Where(t => !MaySetEnvironment(t)).Select(t => t.FullName ?? t.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.True(offenders.Count == 0,
            LintReport.Of(
                "A test class that calls Environment.SetEnvironmentVariable must be in a DisableParallelization collection (or NativeEngine), or it hands its value to every class running beside it.",
                offenders,
                "inject the value instead, or add [Collection(\"EnvSerialized\")] to the class."));
    }

    [Fact]
    public void TheDecision_RejectsUnserializedAndAcceptsSerialized()
    {
        Assert.False(MaySetEnvironment(typeof(NoCollection)));
        Assert.False(MaySetEnvironment(typeof(ParallelCollection)));
        Assert.True(MaySetEnvironment(typeof(SerializedCollection)));
        Assert.True(MaySetEnvironment(typeof(NativeEngineMember)));
    }

    [Fact]
    public void TheEnvSerializedCollection_DisablesParallelization() =>
        Assert.True(typeof(EnvSerializedCollection).GetCustomAttribute<CollectionDefinitionAttribute>()!.DisableParallelization);

    private static bool HasTestCases(Type t) =>
        t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Any(m => m.GetCustomAttribute<FactAttribute>() != null || m.GetCustomAttribute<TheoryAttribute>() != null);

    private sealed class NoCollection;

    [Collection("SomeParallelCollection")]
    private sealed class ParallelCollection;

    [Collection("EnvSerialized")]
    private sealed class SerializedCollection;

    [Collection("NativeEngine")]
    private sealed class NativeEngineMember;
}
