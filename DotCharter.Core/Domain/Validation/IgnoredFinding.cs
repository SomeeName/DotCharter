namespace DotCharter.Core.Domain.Validation;

/// <summary>Who ignored a finding: the charter in the Issues tab, or an AI app through an MCP proposal.</summary>
public enum IgnoredFindingSource
{
    /// <summary>Not recorded: the entry comes from a project saved before the who and when were kept.</summary>
    Unknown,
    Charter,
    Mcp
}

/// <summary>
///     One chart-check WARNING the charter accepted as intended: the rule's code, the finding's English
///     sentence and a fingerprint of its subject (the element or lyric line it is about, as it stood when ignored).
///     The Issues tab hides a finding whose three values match; an edit to the subject changes the fingerprint, so
///     the finding comes back. Saved in the project as <c>&lt;dcIgnoredFindings&gt;</c>. An export ERROR is never
///     ignored: the Issues tab only matches warnings, and export validation never reads this list.
///     <para>
///         <see cref="By" /> and <see cref="At" /> say who ignored it and when, so the Issues tab can show it. They are
///         not part of the match: two entries for the same finding are equal whoever made them.
///     </para>
/// </summary>
public sealed record IgnoredFinding(string Code, string Message, string Subject)
{
    /// <summary>Who ignored it; <see cref="IgnoredFindingSource.Unknown" /> for an entry from an older project file.</summary>
    public IgnoredFindingSource By { get; init; }

    /// <summary>When it was ignored; null for an entry from an older project file.</summary>
    public DateTimeOffset? At { get; init; }

    /// <summary>Why the charter left it: free text, empty when none was given or for an older project file. Not part of the match.</summary>
    public string Reason { get; init; } = "";

    public bool Equals(IgnoredFinding? other) =>
        other is not null && string.Equals(Code, other.Code, StringComparison.Ordinal)
        && string.Equals(Message, other.Message, StringComparison.Ordinal) && string.Equals(Subject, other.Subject, StringComparison.Ordinal);

    public override int GetHashCode() => HashCode.Combine(Code, Message, Subject);
}
