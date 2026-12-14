// Culture setup at startup: the community language packs, then the language the user chose.
namespace DotCharter.UI;

/// <summary>Sets the UI language before any view is built.</summary>
internal static class AppCultureSetup
{
    /// <summary>Loads the community packs under <paramref name="configRoot" />, then applies <paramref name="configuredCulture" />.</summary>
    internal static void Apply(ILocalizationService localization, string? configuredCulture, string configRoot)
    {
        // Community language packs live in <ConfigRoot>/languages/*.json. On a
        // portable install ConfigRoot IS the install dir, so this folder is on
        // PayloadReceiptFilter's excluded-dirs list (an update payload may never
        // carry it, so a community pack is never overwritten).
        localization.LoadCommunityLanguages(CommunityLanguagesFolder(configRoot));
        localization.SetConfiguredCulture(configuredCulture);
    }

    /// <summary>Where the community language packs live.</summary>
    internal static string CommunityLanguagesFolder(string configRoot) => Path.Combine(configRoot, "languages");
}
