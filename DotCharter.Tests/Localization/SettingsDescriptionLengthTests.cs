using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DotCharter.Presentation.Screens.Settings;

namespace DotCharter.Tests.Localization;

/// <summary>
///     Every description on the Settings pages is one short sentence in every language: a row's description, a group's
///     subtitle, a help line and a tooltip. A paragraph there is a sign the setting needs a plainer name or a clause, not
///     more text.
/// </summary>
public sealed partial class SettingsDescriptionLengthTests
{
    /// <summary>The longest description each language may show, in characters.</summary>
    private static readonly (string File, int MaxLength)[] Cultures =
    [
        ("Resources.resx", 110),
        ("Resources.de-DE.resx", 140),
        ("Resources.ja-JP.resx", 70)
    ];

    /// <summary>The TextBlock classes that show a description under a row or a group title.</summary>
    private static readonly string[] DescriptionClasses = ["SettingDesc", "GroupSubtitle", "HelpText", "AdvancedSubtitle", "Caption"];

    public static TheoryData<string> Files => [.. Cultures.Select(c => c.File)];

    [Fact]
    public void TheScan_FindsTheSettingsDescriptions()
    {
        var keys = DescriptionKeys();
        Assert.True(keys.Count > 200, $"only {keys.Count} description keys found; the scan of the Settings views broke");
        Assert.Contains("Settings_Tip_Rule_Notes", keys);
        Assert.Contains("Settings_ChartingRules_Checked_Subtitle", keys);
        Assert.Contains("DropTuner_Engine_Tip", keys);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void EverySettingsDescription_IsOneShortSentence(string file)
    {
        var max = Cultures.Single(c => c.File == file).MaxLength;
        var values = Values(file);
        var offenders = new List<string>();
        foreach (var key in DescriptionKeys().Order(StringComparer.Ordinal))
        {
            Assert.True(values.TryGetValue(key, out var value), $"{file} has no '{key}'.");
            var problems = Problems(value, max);
            if (problems.Count > 0) offenders.Add($"{key} ({string.Join(", ", problems)}): {value}");
        }

        Assert.True(offenders.Count == 0,
            $"{offenders.Count} settings descriptions in {file} are longer than one sentence of {max} characters:\n" +
            string.Join("\n", offenders));
    }

    [Theory]
    [InlineData("Short and plain.", true)]
    [InlineData("Lower is faster, and 1.3 is the default.", true)]
    [InlineData("Saves a yt-dlp.exe path (.psarc is unaffected).", true)]
    [InlineData("First sentence. Second sentence.", false)]
    [InlineData("最初の文です。次の文です。", false)]
    public void TheSentenceCount_ReadsDecimalsAndFileNamesAsOneSentence(string value, bool oneSentence) =>
        Assert.Equal(oneSentence, Problems(value, 110).Count == 0);

    private static List<string> Problems(string value, int max)
    {
        var problems = new List<string>();
        if (value.Length > max) problems.Add($"{value.Length} characters");
        var body = TrailingStop().Replace(value.Trim(), "");
        if (InnerStop().IsMatch(body)) problems.Add("more than one sentence");
        return problems;
    }

    /// <summary>The resx keys of every description the Settings views and the tabs' search rows show.</summary>
    private static HashSet<string> DescriptionKeys()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var views = Path.Combine(TestPaths.RepoRoot(), "DotCharter.UI", "Views", "Settings");
        foreach (var path in Directory.EnumerateFiles(views, "*.axaml"))
        {
            foreach (Match element in Element().Matches(File.ReadAllText(path)))
            {
                var text = element.Value;
                foreach (Match tip in ToolTipKey().Matches(text)) keys.Add(tip.Groups["k"].Value);
                if (!DescriptionClasses.Any(c => Regex.IsMatch(text, $@"Classes=""[^""]*\b{c}\b"))) continue;
                foreach (Match desc in TextKey().Matches(text)) keys.Add(desc.Groups["k"].Value);
            }
        }

        var rows = typeof(SettingsTabRows).Assembly.GetTypes()
            .Where(t => !t.ContainsGenericParameters)
            .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            .Where(f => f.FieldType == typeof(SettingsTabRows))
            .Select(f => (SettingsTabRows)f.GetValue(null)!);
        foreach (var group in rows.SelectMany(r => r.Specs))
        {
            if (group.SubtitleKey is { } subtitle) keys.Add(subtitle);
            foreach (var row in group.Rows)
            {
                if (row.DescriptionKey is { } description) keys.Add(description);
            }
        }

        return keys;
    }

    private static Dictionary<string, string> Values(string file) =>
        XDocument.Load(Path.Combine(TestPaths.RepoRoot(), "DotCharter.Localization", file)).Root!
            .Elements("data")
            .ToDictionary(d => d.Attribute("name")!.Value, d => d.Element("value")?.Value ?? "", StringComparer.Ordinal);

    [GeneratedRegex(@"<[A-Za-z][\w:.]*\b[^<>]*?>", RegexOptions.Singleline)]
    private static partial Regex Element();

    [GeneratedRegex(@"ToolTip\.Tip=""\{localization:Loc\s+(?<k>\w+)\}""")]
    private static partial Regex ToolTipKey();

    [GeneratedRegex(@"\bText=""\{localization:Loc\s+(?<k>\w+)\}""")]
    private static partial Regex TextKey();

    [GeneratedRegex(@"[.!?。！？]+$")]
    private static partial Regex TrailingStop();

    [GeneratedRegex(@"[.!?]\s|[。！？]")]
    private static partial Regex InnerStop();
}
