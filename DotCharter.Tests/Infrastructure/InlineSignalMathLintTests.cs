using System.Text.RegularExpressions;

namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     The amplitude-to-dB, dB-to-amplitude and Hz-to-MIDI formulas live in ONE place each:
///     <c>DbMath</c> (Core) or, where the project references it, <c>JuceSharp.Dsp.PitchMath.HzToMidi</c>.
///     Inline copies drifted apart (different floors, different silence results; #1691). Every call names
///     its floor. A copy that must stay inline (real-time code) goes in <see cref="Exceptions" /> with the reason.
/// </summary>
public sealed class InlineSignalMathLintTests
{
    private static readonly Regex TwentyTimesLog10 = new(
        @"\b20(?:\.0)?f?\s*\*\s*(?:Math|MathF)\s*\.\s*Log10|(?:Math|MathF)\s*\.\s*Log10\s*\([^;]*\)\s*\*\s*20\b",
        RegexOptions.Singleline);

    private static readonly Regex PowTenOverTwenty = new(
        @"(?:Math|MathF)\s*\.\s*Pow\s*\(\s*10(?:\.0)?f?\s*,[^;]*/\s*20(?:\.0)?f?\s*\)",
        RegexOptions.Singleline);

    private static readonly Regex HzToMidi = new(
        @"\b69(?:\.0)?f?\s*\+\s*12(?:\.0)?f?\s*\*\s*(?:Math|MathF)\s*\.\s*Log2",
        RegexOptions.Singleline);

    /// <summary>Repo-relative paths that may keep an inline copy, each with the reason.</summary>
    private static readonly Dictionary<string, string> Exceptions = new()
    {
        ["DotCharter.Core/Signal/DbMath.cs"] = "the helper itself",
    };

    [Fact]
    public void NoProductionCode_InlinesTheDbOrHzToMidiFormulas()
    {
        var sources = ProductionSources();
        Assert.True(sources.Count > 1000, $"only {sources.Count} production sources were enumerated: the glob is broken.");

        var callers = sources.Count(f => RepoSnapshot.ReadAllText(f).Contains("DbMath.ToDb(", StringComparison.Ordinal));
        Assert.True(callers >= 10, $"only {callers} files call DbMath.ToDb: the lint's subject is gone.");

        var offenders = sources
            .Select(f => (Path: Path.GetRelativePath(TestPaths.RepoRoot(), f).Replace('\\', '/'), Text: SourceText.StripCommentLines(RepoSnapshot.ReadAllText(f))))
            .Where(f => !Exceptions.ContainsKey(f.Path))
            .Where(f => TwentyTimesLog10.IsMatch(f.Text) || PowTenOverTwenty.IsMatch(f.Text) || HzToMidi.IsMatch(f.Text))
            .Select(f => f.Path)
            .ToList();

        Assert.True(offenders.Count == 0,
            "use DbMath.ToDb(x, floorDb) / DbMath.FromDb(db) (DotCharter.Core) and PitchMath.HzToMidi (JuceSharp.Dsp) or DbMath.HzToMidi" +
            " instead of an inline 20 * Log10, Pow(10, x / 20) or 69 + 12 * Log2 formula:" +
            Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void EveryException_StillNeedsItsEntry()
    {
        foreach (var path in Exceptions.Keys)
        {
            var full = Path.Combine(TestPaths.RepoRoot(), path);
            Assert.True(File.Exists(full), $"{path} is listed as an exception but does not exist.");
            var text = RepoSnapshot.ReadAllText(full);
            Assert.True(
                TwentyTimesLog10.IsMatch(text) || PowTenOverTwenty.IsMatch(text) || HzToMidi.IsMatch(text),
                $"{path} no longer contains an inline copy: remove it from Exceptions.");
        }
    }

    [Theory]
    [InlineData("var db = 20 * Math.Log10(x);")]
    [InlineData("var db = 20.0 * Math.Log10(x);")]
    [InlineData("var db = 20f * MathF.Log10(x);")]
    [InlineData("var db = Math.Log10(x) * 20;")]
    [InlineData("var db = 20.0\n    * Math.Log10(x);")]
    public void TheDbLint_MatchesTheInlineShapes(string code) => Assert.Matches(TwentyTimesLog10, code);

    [Theory]
    [InlineData("var g = Math.Pow(10.0, db / 20.0);")]
    [InlineData("var g = MathF.Pow(10f, db / 20f);")]
    public void ThePowLint_MatchesTheInlineShapes(string code) => Assert.Matches(PowTenOverTwenty, code);

    [Theory]
    [InlineData("var m = 69 + 12 * Math.Log2(hz / 440.0);")]
    [InlineData("var m = 69.0 + 12.0 * Math.Log2(f / 440.0);")]
    [InlineData("var m = 69f + 12f * MathF.Log2(f / 440f);")]
    public void TheHzLint_MatchesTheInlineShapes(string code) => Assert.Matches(HzToMidi, code);

    [Fact]
    public void TheLints_IgnoreHelperCallsAndOtherMath()
    {
        const string code = "var db = DbMath.ToDb(x, -60); var c = 1200.0 * Math.Log2(a / b); var s = Math.Pow(10, k) / 20;";
        Assert.DoesNotMatch(TwentyTimesLog10, code);
        Assert.DoesNotMatch(PowTenOverTwenty, code);
        Assert.DoesNotMatch(HzToMidi, code);
    }

    private static List<string> ProductionSources() =>
        Directory.EnumerateDirectories(TestPaths.RepoRoot(), "DotCharter.*")
            .Where(d => !Path.GetFileName(d).StartsWith("DotCharter.Tests", StringComparison.Ordinal))
            .SelectMany(d => RepoSnapshot.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories))
            .Where(f => !Regex.IsMatch(f, @"[\/](obj|bin)[\/]"))
            .ToList();
}
