using System.Diagnostics;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Services.Update;

namespace DotCharter.Tests.Services.Update;

/// <summary>
/// Every project load reads the file's writer stamp through the SemVer parser
/// (<see cref="RscpFormatContract.IsNewerThanCurrent" />). It used to be a regex
/// with a one-second match timeout, so a busy machine or a long stamp could make
/// a load throw <see cref="System.Text.RegularExpressions.RegexMatchTimeoutException" />
/// The parser must answer for any input, however long, without throwing.
/// </summary>
public sealed class SemanticVersionParseTests
{
    [Theory]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData(" V0.0.0 ", "0.0.0")]
    [InlineData("1.0.0-beta.1+local", "1.0.0-beta.1")]
    [InlineData("1.0.0-x-y-z.--", "1.0.0-x-y-z.--")]
    [InlineData("1.0.0+build.7", "1.0.0")]
    [InlineData("1.0.0+a-b", "1.0.0")]
    [InlineData("1.0.0-0.3.7", "1.0.0-0.3.7")]
    [InlineData("10.20.30-rc.1+a.b", "10.20.30-rc.1")]
    public void Accepts_valid_versions(string tag, string expected) =>
        Assert.Equal(expected, SemanticVersionRules.ParseTag(tag));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1.2")]
    [InlineData("1.2.3.4")]
    [InlineData("01.2.3")]
    [InlineData("1.02.3")]
    [InlineData("1.2.3-")]
    [InlineData("1.2.3-a..b")]
    [InlineData("1.2.3-a.")]
    [InlineData("1.2.3+")]
    [InlineData("1.2.3+a+b")]
    [InlineData("1.2.3-01")]
    [InlineData("1.2.3-a_b")]
    [InlineData("1.2.3-é")]
    [InlineData("1.2 .3")]
    [InlineData("١.2.3")]
    [InlineData("vv1.2.3")]
    public void Rejects_invalid_versions(string? tag) => Assert.Null(SemanticVersionRules.ParseTag(tag));

    [Fact]
    public void A_huge_malformed_writer_stamp_loads_without_a_regex_timeout()
    {
        // The worst case for the old pattern: a valid core, then a prerelease
        // run long enough that the one-second budget ran out before the
        // trailing bad character was reached.
        var stamp = "1.0.0-" + new string('a', 40_000_000) + "!";

        var clock = Stopwatch.StartNew();
        var newer = RscpFormatContract.IsNewerThanCurrent(stamp);
        clock.Stop();

        Assert.False(newer);
        TestContext.Current.SendDiagnosticMessage($"40M-char stamp parsed in {clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void A_huge_valid_prerelease_still_parses()
    {
        var text = "2.0.0-" + string.Join('.', Enumerable.Repeat("rc-1", 2_000_000));
        Assert.Equal(text, SemanticVersionRules.ParseTag(text + "+meta"));
    }
}
