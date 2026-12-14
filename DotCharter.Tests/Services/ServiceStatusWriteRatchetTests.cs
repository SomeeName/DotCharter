using System.Text.RegularExpressions;

namespace DotCharter.Tests.Services;

/// <summary>
///     #1667: a service command returns a <c>CommandResult</c> and the UI turns it into the status line, so the
///     services never write <c>MainDisplayMessage</c> themselves. The count in <c>DotCharter.Services</c> is pinned at
///     zero for good.
/// </summary>
public sealed class ServiceStatusWriteRatchetTests
{
    /// <summary>The <c>MainDisplayMessage =</c> writes allowed in <c>DotCharter.Services</c>: none.</summary>
    private const int Pinned = 0;

    private static readonly Regex Write = new(@"\bMainDisplayMessage\s*=(?![=>])", RegexOptions.Compiled);

    [Fact]
    public void ServicesNeverWriteTheStatusLine()
    {
        var count = RepoSnapshot.ProductSources
            .Where(file => file.StartsWith("DotCharter.Services/", StringComparison.Ordinal))
            .Sum(file => Write.Matches(SourceText.StripCommentLines(RepoSnapshot.Text(file) ?? "")).Count);

        Assert.True(count == Pinned,
            $"DotCharter.Services writes MainDisplayMessage {count} times; it must be {Pinned}. " +
            "Return a CommandResult and let the caller show it (DotCharter.Presentation.CommandResultText), " +
            "or report it through ProjectState.Report.");
    }
}
