namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     Probes for <see cref="CodeSize" /> (#1795), the measure behind every size budget: comments, blank lines and
///     re-flowed whitespace change nothing, one more statement does.
/// </summary>
public sealed class CodeSizeTests
{
    private const string Plain = """
        namespace P;

        public sealed class Big
        {
            public int Sum(int a, int b)
            {
                var total = a + b;
                return total;
            }
        }
        """;

    private const string Commented = """
        // A header comment.
        namespace P;

        /// <summary>Doc comments do not count.</summary>
        public sealed class Big
        {
            #region Sums

            /* A block comment
               over two lines. */
            public int Sum(int a, int b)
            {

                var total = a + b; // a trailing note


                return total;
            }

            #endregion
        }
        """;

    private const string Joined = "namespace P; public sealed class Big { public int Sum(int a, int b) { var total = a + b; return total; } }";

    private const string MoreCode = """
        namespace P;

        public sealed class Big
        {
            public int Sum(int a, int b)
            {
                var total = a + b;
                total += 1;
                return total;
            }
        }
        """;

    [Fact]
    public void Probe_comments_and_blank_lines_change_nothing()
    {
        Assert.Equal(CodeSize.Bytes(Plain), CodeSize.Bytes(Commented));
        Assert.Equal(CodeSize.Lines(Plain), CodeSize.Lines(Commented));
        Assert.Equal(Member(Plain), Member(Commented));
    }

    [Fact]
    public void Probe_joining_lines_gains_no_bytes()
    {
        Assert.Equal(CodeSize.Bytes(Plain), CodeSize.Bytes(Joined));
        Assert.True(CodeSize.Lines(Joined) < CodeSize.Lines(Plain));
    }

    [Fact]
    public void Probe_more_code_counts()
    {
        Assert.True(CodeSize.Bytes(MoreCode) > CodeSize.Bytes(Commented));
        Assert.Equal(CodeSize.Lines(Plain) + 1, CodeSize.Lines(MoreCode));
        Assert.Equal(Member(Plain) + 1, Member(MoreCode));
    }

    [Fact]
    public void Probe_markup_comments_and_whitespace_change_nothing()
    {
        const string markup = "<Grid>\n  <TextBlock Text=\"a\" />\n</Grid>\n";
        const string commented = "<!-- header -->\n<Grid>\n\n    <!-- a note -->\n    <TextBlock   Text=\"a\" />\n\n</Grid>\n";

        Assert.Equal(CodeSize.MarkupBytes(markup), CodeSize.MarkupBytes(commented));
        Assert.True(CodeSize.MarkupBytes(markup.Replace("</Grid>", "<Border />\n</Grid>", StringComparison.Ordinal)) > CodeSize.MarkupBytes(commented));
    }

    [Fact]
    public void A_multi_line_literal_counts_every_line()
    {
        const string source = "class A { string S = \"\"\"\n    one\n    two\n    \"\"\"; }";
        Assert.Equal(4, CodeSize.Lines(source));
    }

    private static int Member(string source) => MethodComplexityMeter.Measure("P/Big.cs", source).Single().Lines;
}
