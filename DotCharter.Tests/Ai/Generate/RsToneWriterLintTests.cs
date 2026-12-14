
namespace DotCharter.Tests.Ai.Generate;

/// <summary>
///     The code that builds a Rocksmith tone from proposed values (the MCP tone proposals and the rig
///     import) reaches <c>RsToneCatalogValidation</c> and never clamps a knob: a value outside the game's
///     range is refused with its reason. What the check refuses is pinned by <see cref="RsToneCatalogValidationTests" />.
/// </summary>
public sealed class RsToneWriterLintTests
{
    private static IEnumerable<string> Subjects()
    {
        var services = Path.Combine(TestPaths.RepoRoot(), "DotCharter.Services");
        return RepoSnapshot.GetFiles(Path.Combine(services, "Editing", "Proposals"), "*.cs", SearchOption.AllDirectories)
            .Append(Path.Combine(services, "Editing", "Tones", "RigToneImport.cs"))
            .Append(Path.Combine(services, "Ai", "Generate", "RsToneCatalogValidation.cs"));
    }

    private static string Code(string file) => SourceText.StripComments(RepoSnapshot.ReadAllText(file));

    [Fact]
    public void EveryFileThatBuildsOrWritesATone_AlsoReachesTheValidator()
    {
        var builders = Subjects()
            .Where(f => Code(f) is var code && (code.Contains("new RsAmp(", StringComparison.Ordinal) ||
                                                code.Contains("RsToneJsonWriter.Write(", StringComparison.Ordinal)))
            .ToList();

        Assert.Contains(builders, f => Path.GetFileName(f) == "ToneGearPlan.cs");
        Assert.DoesNotContain(builders, f => !Code(f).Contains("RsToneCatalogValidation.", StringComparison.Ordinal));
    }

    [Fact]
    public void NoneOfThemClampsAKnobInsteadOfRefusingIt() =>
        Assert.DoesNotContain(Subjects(), f => Code(f).Contains("ClampKnobValue", StringComparison.Ordinal));
}
