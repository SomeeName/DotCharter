using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     How every size budget measures source (#1795): code only. Comments, blank lines, <c>#region</c> lines and the
///     whitespace between tokens do not count, so deleting comments, joining lines or re-indenting gains nothing. The
///     only way under a limit is less code.
///     <para>
///         <b>C# lines</b> are the lines that hold at least one token. <b>C# bytes</b> are the UTF-8 bytes of the
///         tokens themselves (a string literal counts whole). <b>Markup bytes</b> are the non-whitespace UTF-8 bytes
///         left after <c>&lt;!-- … --&gt;</c> comments are removed.
///     </para>
/// </summary>
internal static class CodeSize
{
    private static readonly CSharpParseOptions PreviewOptions = new(LanguageVersion.Preview);

    /// <summary>Code bytes of a product file: C# by tokens, <c>.axaml</c> as markup.</summary>
    public static int FileBytes(string relative)
    {
        if (!relative.EndsWith(".cs", StringComparison.Ordinal)) return MarkupBytes(RepoSnapshot.RawText(relative) ?? "");

        return RepoSnapshot.Tree(relative) is { } tree ? Bytes(tree.GetRoot()) : 0;
    }

    /// <summary>Code lines of a C# file in the repo.</summary>
    public static int FileLines(string relative) => RepoSnapshot.Tree(relative) is { } tree ? Lines(tree.GetRoot()) : 0;

    /// <summary>Code bytes of C# source.</summary>
    public static int Bytes(string source) => Bytes(Parse(source));

    /// <summary>Code lines of C# source.</summary>
    public static int Lines(string source) => Lines(Parse(source));

    /// <summary>The UTF-8 bytes of the tokens under <paramref name="node" />.</summary>
    public static int Bytes(SyntaxNode node) =>
        Tokens(node).Sum(t => Encoding.UTF8.GetByteCount(t.Text));

    /// <summary>The lines under <paramref name="node" /> that hold at least one token (a multi-line literal counts every line).</summary>
    public static int Lines(SyntaxNode node)
    {
        var text = node.SyntaxTree.GetText();
        var lines = new HashSet<int>();
        foreach (var token in Tokens(node))
        {
            var first = text.Lines.GetLineFromPosition(token.Span.Start).LineNumber;
            var last = text.Lines.GetLineFromPosition(token.Span.End).LineNumber;
            for (var line = first; line <= last; line++) lines.Add(line);
        }

        return lines.Count;
    }

    /// <summary>Non-whitespace UTF-8 bytes of markup without its comments.</summary>
    public static int MarkupBytes(string markup)
    {
        var code = SourceText.StripMarkupComments(markup);
        var bytes = 0;
        foreach (var rune in code.EnumerateRunes())
        {
            if (!Rune.IsWhiteSpace(rune)) bytes += rune.Utf8SequenceLength;
        }

        return bytes;
    }

    private static SyntaxNode Parse(string source) => CSharpSyntaxTree.ParseText(source, PreviewOptions).GetRoot();

    private static IEnumerable<SyntaxToken> Tokens(SyntaxNode node) =>
        node.DescendantTokens().Where(t => !t.IsKind(SyntaxKind.EndOfFileToken) && t.Span.Length > 0);
}
