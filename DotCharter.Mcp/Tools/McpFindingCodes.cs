using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using DotCharter.Core.Domain.Validation;
using DotCharter.Localization;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     get_finding_codes and the <c>meaning</c> of a proposal's finding rows: what each chart finding code means,
///     read from the app's own English finding text (the <c>Validation_*</c> strings the Issues tab shows), never a second
///     copy. A text's placeholders (the phrase name, the fret) read as "…". A code the app has no text for is described
///     by its rule's name.
/// </summary>
internal static partial class McpFindingCodes
{
    private static readonly Lazy<IReadOnlyList<Row>> Rows = new(Build);

    /// <summary>One code: its meaning, its severity and the rule's name.</summary>
    internal sealed record Row(string Code, string Meaning, string Severity, string Rule);

    /// <summary>Every finding code, sorted.</summary>
    public static IReadOnlyList<Row> All => Rows.Value;

    /// <summary>What <paramref name="code" /> means, or null for a code the app does not know.</summary>
    public static string? Meaning(string? code) =>
        code is null ? null : All.FirstOrDefault(r => string.Equals(r.Code, code, StringComparison.Ordinal))?.Meaning;

    public static object List() => new { codes = All.Select(r => new { code = r.Code, meaning = r.Meaning, severity = r.Severity, rule = r.Rule }) };

    private static List<Row> Build()
    {
        var resources = new ResourceManager("DotCharter.Localization.Resources", typeof(LocalizationService).Assembly);
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        if (resources.GetResourceSet(CultureInfo.InvariantCulture, true, true) is { } set)
        {
            foreach (DictionaryEntry entry in set)
            {
                if (entry.Key is string key && key.StartsWith("Validation_", StringComparison.Ordinal) && entry.Value is string text)
                    texts[key] = text;
            }
        }

        var rows = new List<Row>();
        foreach (var type in Enum.GetValues<ArrangementIssueType>())
        {
            var code = type.GetCode();
            if (rows.Any(r => r.Code == code)) continue;
            var name = type.ToString();
            // The rule's own message: the key named after it, else its first variant (Validation_<Name>Note, _One ...).
            var key = texts.ContainsKey("Validation_" + name)
                ? "Validation_" + name
                : texts.Keys.Where(k => k.StartsWith("Validation_" + name, StringComparison.Ordinal)).OrderBy(k => k.Length)
                    .ThenBy(k => k, StringComparer.Ordinal).FirstOrDefault();
            var meaning = key is null ? Words(name) : Placeholder().Replace(texts[key], "…");
            rows.Add(new Row(code, meaning, type.GetSeverity().ToString().ToLowerInvariant(), name));
        }

        return [.. rows.OrderBy(r => r.Code, StringComparer.Ordinal)];
    }

    // "DoubleHarmonic" reads "Double harmonic".
    private static string Words(string name) => name[..1] + Capital().Replace(name[1..], m => " " + m.Value.ToLowerInvariant());

    [GeneratedRegex(@"\{\d+(:[^}]*)?\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex("[A-Z]")]
    private static partial Regex Capital();
}
