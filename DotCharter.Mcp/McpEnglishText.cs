using System.ComponentModel;
using System.Globalization;
using System.Resources;
using DotCharter.Localization;

namespace DotCharter.Mcp;

/// <summary>
///     The app's strings in English whatever language the UI uses: what an AI client reads (a
///     finding's message) is always English, so the same chart reads the same to every client.
/// </summary>
internal sealed class McpEnglishText : ILocalizationService
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    private readonly ResourceManager _resources = new("DotCharter.Localization.Resources", typeof(LocalizationService).Assembly);

    public event PropertyChangedEventHandler? PropertyChanged
    {
        add { }
        remove { }
    }

    public IReadOnlyList<LanguageOption> LanguageOptions => [];
    public string ConfiguredCulture => English.Name;
    public CultureInfo Culture => English;
    public bool IsRightToLeft => false;

    public string this[string key] => string.IsNullOrWhiteSpace(key) ? string.Empty : _resources.GetString(key, English) ?? key;

    public string Format(string key, params object[] args) => string.Format(English, this[key], args);

    public string Plural(string oneKey, string manyKey, int count, params object[] extra) =>
        LocalizationService.FormatPlural(k => this[k], English, oneKey, manyKey, count, extra);

    public string PluralWith(string oneKey, string manyKey, int count, params object[] args) =>
        string.Format(English, this[LocalizationService.PluralKey(oneKey, manyKey, count)], args);

    public void SetConfiguredCulture(string? configValue) { }

    public void LoadCommunityLanguages(string folder) { }
}
